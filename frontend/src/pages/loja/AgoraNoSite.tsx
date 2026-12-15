import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { SectionCard } from '../../components/ui';
import { apiErrorMessage } from '../../lib/errors';
import { visitasApi, type Presenca } from '../../lib/loja/visitas';
import { Percurso, TIPO, eur, tempo } from './visitasUi';

/**
 * 15/12 (Bruno: «devia saber onde ela anda, em que página, a fazer o quê, há quanto tempo»): quem está no
 * lopestech.pt AGORA — página atual, há quanto tempo lá está, duração da visita e se já tem carrinho/checkout.
 * O site manda um sinal a cada 20 s com o separador visível; atualiza aqui a cada 10 s.
 */

const segDesde = (iso: string, agora: number) => Math.max(0, Math.round((agora - new Date(iso).getTime()) / 1000));

function Linha({ p, agora }: { p: Presenca; agora: number }) {
  const [aberta, setAberta] = useState(false);
  const etapas = [
    p.carrinho && { t: 'carrinho', c: TIPO.carrinho.cor },
    p.checkout && { t: `checkout${p.valor != null && !p.pagamento && !p.comprou ? ` ${eur(p.valor)}` : ''}`, c: TIPO.checkout.cor },
    p.pagamento && !p.comprou && { t: `a pagar${p.encomenda ? ` ${p.encomenda}` : ''}`, c: TIPO.pagamento.cor },
    p.comprou && { t: `comprou${p.valor != null ? ` ${eur(p.valor)}` : ''}`, c: TIPO.compra.cor },
  ].filter(Boolean) as { t: string; c: string }[];
  return (
    <li className="border-b border-zinc-100 last:border-0 dark:border-zinc-800">
      <button type="button" onClick={() => setAberta((v) => !v)} aria-expanded={aberta}
        className="flex w-full flex-wrap items-center gap-x-3 gap-y-1 px-4 py-2.5 text-left hover:bg-zinc-50 dark:hover:bg-zinc-800/40">
        <span className={`h-2.5 w-2.5 flex-none rounded-full ${p.ativo ? 'animate-pulse bg-emerald-500' : 'bg-zinc-300 dark:bg-zinc-600'}`}
          title={p.ativo ? 'No site agora' : 'Separador escondido ou saiu'} />
        <span className="min-w-0 flex-1 text-sm">
          <span className="font-medium">{p.cliente ?? `Visitante ${p.visitante.slice(0, 6)}`}</span>
          <span className="ml-2 text-zinc-500">{p.dispositivo ?? '?'} {p.sistema ?? ''} · {p.origem ?? 'direto'}</span>
          <span className="block truncate text-zinc-700 dark:text-zinc-200" title={p.caminho ?? ''}>
            {p.ativo ? 'Está em' : 'Esteve em'} <b>{p.titulo ?? p.caminho ?? '—'}</b>
            <span className="ml-1 text-xs text-zinc-500">{p.caminho}</span>
          </span>
        </span>
        <span className="text-right text-xs tabular-nums text-zinc-500">
          {p.ativo ? `nesta página há ${tempo(segDesde(p.paginaDesde, agora))}` : `visto há ${tempo(segDesde(p.ultimoSinal, agora))}`}
          <br />visita de {tempo(segDesde(p.inicio, agora))} · {p.paginas} pág.
        </span>
        {etapas.length > 0 && <span className="flex w-full flex-wrap gap-1 sm:w-auto">{etapas.map((e) => <span key={e.t} className={`rounded px-1.5 py-0.5 text-xs font-medium ${e.c}`}>{e.t}</span>)}</span>}
      </button>
      {aberta && <div className="px-4 pb-3"><Percurso sessao={p.sessao} /></div>}
    </li>
  );
}

export function AgoraNoSite() {
  const q = useQuery({ queryKey: ['loja', 'visitas', 'agora'], queryFn: visitasApi.agora, refetchInterval: 10_000 });
  // Relógio local para os «há X s» andarem entre atualizações.
  const [agora, setAgora] = useState(() => Date.now());
  useEffect(() => { const t = setInterval(() => setAgora(Date.now()), 1000); return () => clearInterval(t); }, []);
  const lista = q.data ?? [];
  const ativos = lista.filter((p) => p.ativo).length;
  return (
    <SectionCard
      title={`Agora no site · ${ativos} ${ativos === 1 ? 'pessoa' : 'pessoas'}`}
      className={ativos > 0 ? 'ring-1 ring-emerald-300 dark:ring-emerald-800' : ''}
      bodyClassName="p-0"
    >
      {q.isError ? <p className="p-4 text-sm text-rose-600">{apiErrorMessage(q.error)}</p>
        : lista.length === 0 ? (
          <p className="p-4 text-sm text-zinc-500">
            {q.isLoading ? 'A ver quem está no site…' : 'Ninguém no site neste momento. Quem entrar aparece aqui em segundos (as tuas visitas não contam).'}
          </p>
        ) : (
          <>
            <ul>{lista.map((p) => <Linha key={p.sessao} p={p} agora={agora} />)}</ul>
            <p className="px-4 py-2 text-xs text-zinc-500">Verde = no site agora. Cinzento = esteve nos últimos 15 min. Clica para ver o percurso. Nome só aparece se tiver conta com sessão iniciada ou depois de encomendar.</p>
          </>
        )}
    </SectionCard>
  );
}
