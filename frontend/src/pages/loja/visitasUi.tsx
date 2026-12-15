import { useQuery } from '@tanstack/react-query';
import { apiErrorMessage } from '../../lib/errors';
import { visitasApi, type EventoVisita } from '../../lib/loja/visitas';

// Partes das Visitas do site usadas também noutras páginas (ex.: o percurso de quem fez uma encomenda).

export const tempo = (s: number) => (s < 60 ? `${s} s` : s < 3600 ? `${Math.floor(s / 60)} min ${s % 60 ? `${s % 60} s` : ''}`.trim() : `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min`);
export const eur = (v: number) => `${v.toFixed(2).replace('.', ',')} €`;

export const TIPO: Record<string, { label: string; cor: string }> = {
  pagina: { label: 'Página', cor: 'bg-zinc-100 text-zinc-700 dark:bg-zinc-800 dark:text-zinc-300' },
  saida: { label: 'Saiu da página', cor: 'bg-zinc-50 text-zinc-500 dark:bg-zinc-900 dark:text-zinc-400' },
  pesquisa: { label: 'Pesquisou', cor: 'bg-sky-100 text-sky-800 dark:bg-sky-950/40 dark:text-sky-300' },
  produto: { label: 'Viu produto', cor: 'bg-violet-100 text-violet-800 dark:bg-violet-950/40 dark:text-violet-300' },
  carrinho: { label: 'Pôs no carrinho', cor: 'bg-amber-100 text-amber-800 dark:bg-amber-950/40 dark:text-amber-300' },
  remover: { label: 'Tirou do carrinho', cor: 'bg-zinc-100 text-zinc-600 dark:bg-zinc-800 dark:text-zinc-400' },
  checkout: { label: 'Abriu o checkout', cor: 'bg-orange-100 text-orange-800 dark:bg-orange-950/40 dark:text-orange-300' },
  pagamento: { label: 'Iniciou pagamento', cor: 'bg-orange-200 text-orange-900 dark:bg-orange-900/40 dark:text-orange-200' },
  compra: { label: 'Comprou', cor: 'bg-emerald-100 text-emerald-800 dark:bg-emerald-950/40 dark:text-emerald-300' },
  contacto: { label: 'Contactou', cor: 'bg-teal-100 text-teal-800 dark:bg-teal-950/40 dark:text-teal-300' },
};

/** Percurso de uma visita: páginas, tempo em cada uma, pesquisas, carrinho, checkout, pagamento. */
export function Percurso({ sessao }: { sessao: string }) {
  const q = useQuery({ queryKey: ['loja', 'visitas', 'sessao', sessao], queryFn: () => visitasApi.sessao(sessao), refetchInterval: 15_000 });
  if (q.isLoading) return <p className="px-4 py-3 text-sm text-zinc-500">A carregar o percurso…</p>;
  if (q.isError) return <p className="px-4 py-3 text-sm text-rose-600">{apiErrorMessage(q.error)}</p>;
  const ev = (q.data ?? []).filter((e) => !(e.tipo === 'saida' && !e.duracao));
  return (
    <ol className="space-y-1 border-l-2 border-zinc-200 py-2 pl-4 dark:border-zinc-700">
      {ev.map((e: EventoVisita, i) => {
        const t = TIPO[e.tipo] ?? { label: e.tipo, cor: 'bg-zinc-100' };
        return (
          <li key={i} className="flex flex-wrap items-baseline gap-2 text-sm">
            <span className="w-12 flex-none tabular-nums text-xs text-zinc-500">{new Date(e.em).toLocaleTimeString('pt-PT', { hour: '2-digit', minute: '2-digit', second: '2-digit' })}</span>
            <span className={`rounded px-1.5 py-0.5 text-xs font-medium ${t.cor}`}>{t.label}</span>
            {e.tipo === 'pagina' && <span className="text-zinc-700 dark:text-zinc-200">{e.titulo ?? e.caminho} <span className="text-xs text-zinc-500">{e.caminho}</span>{e.origem ? <span className="ml-1 text-xs text-zinc-500">· veio de {e.origem}</span> : null}</span>}
            {e.tipo === 'saida' && <span className="text-xs text-zinc-500">{e.caminho} · ficou {tempo(e.duracao ?? 0)}{e.scroll != null ? ` · viu ${e.scroll}% da página` : ''}</span>}
            {e.tipo === 'pesquisa' && <span>«{e.termo}» {e.resultados === 0 ? <b className="text-rose-600">sem resultados</b> : e.resultados != null ? <span className="text-xs text-zinc-500">{e.resultados} resultado(s)</span> : null}</span>}
            {['produto', 'carrinho', 'remover'].includes(e.tipo) && <span>{e.produto}{e.valor != null ? ` · ${eur(e.valor)}` : ''}</span>}
            {['checkout', 'pagamento', 'compra'].includes(e.tipo) && <span>{e.termo ? `${e.termo} · ` : ''}{e.valor != null ? eur(e.valor) : ''}{e.encomenda ? ` · ${e.encomenda}` : ''}</span>}
            {e.tipo === 'contacto' && <span>{e.termo}</span>}
          </li>
        );
      })}
    </ol>
  );
}
