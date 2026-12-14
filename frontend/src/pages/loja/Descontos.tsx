import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, TicketPercent, Trash2 } from 'lucide-react';
import { Button, EmptyState, PageHeader, SkeletonTable } from '../../components/ui';
import { inputCls, labelCls } from '../../components/ui/formClasses';
import { useConfirm } from '../../components/ConfirmDialog';
import { apiErrorMessage } from '../../lib/errors';
import { toast } from '../../lib/toast';
import { euro } from '../../lib/loja/api';
import { descontosApi, type CodigoDesconto } from '../../lib/loja/encomendas';

const COR: Record<CodigoDesconto['estado'], string> = {
  Ativo: 'bg-emerald-100 text-emerald-800',
  Usado: 'bg-zinc-100 text-zinc-600',
  Expirado: 'bg-amber-100 text-amber-800',
  Desativado: 'bg-zinc-100 text-zinc-500',
};

const numero = (t: string) => Number(t.replace(',', '.'));

/**
 * 14/12/2026: códigos de desconto da loja online. O dono cria (ex.: 8 € de uso único para um cliente), o cliente
 * escreve no carrinho do lopestech.pt e o desconto vai para a encomenda, a venda e a fatura do Moloni.
 */
export default function Descontos() {
  const qc = useQueryClient();
  const lista = useQuery({ queryKey: ['loja', 'descontos'], queryFn: descontosApi.list });

  const [codigo, setCodigo] = useState('');
  const [percentagem, setPercentagem] = useState(false);
  const [valor, setValor] = useState('');
  const [unico, setUnico] = useState(true);
  const [usos, setUsos] = useState('');
  const [validoAte, setValidoAte] = useState('');
  const [minimo, setMinimo] = useState('');
  const [nota, setNota] = useState('');

  const criar = useMutation({
    mutationFn: descontosApi.criar,
    onSuccess: (c) => {
      qc.invalidateQueries({ queryKey: ['loja', 'descontos'] });
      toast.success(`Código ${c.codigo} criado`, c.descricao);
      navigator.clipboard?.writeText(c.codigo).catch(() => undefined);
      setCodigo(''); setValor(''); setUsos(''); setValidoAte(''); setMinimo(''); setNota('');
    },
    onError: (err) => toast.fromError(err, 'Não foi possível criar o código.'),
  });

  const submeter = (ev: FormEvent) => {
    ev.preventDefault();
    const v = numero(valor);
    if (!Number.isFinite(v) || v <= 0) { toast.error('Valor em falta', percentagem ? 'Escreve a percentagem (ex.: 10).' : 'Escreve os euros de desconto (ex.: 8).'); return; }
    const max = unico ? 1 : usos.trim() ? Math.trunc(numero(usos)) : null;
    criar.mutate({
      codigo: codigo.trim() || null,
      percentagem,
      valor: v,
      utilizacoesMax: max,
      validoAte: validoAte || null,
      minimo: minimo.trim() ? numero(minimo) : null,
      nota: nota.trim() || null,
    });
  };

  return (
    <div className="space-y-4">
      <PageHeader
        title="Códigos de desconto"
        description="O cliente escreve o código no carrinho de lopestech.pt/loja. O desconto é só nos produtos (os portes ficam) e aparece na fatura."
        actions={<Link to="/loja/encomendas" className="text-sm font-medium text-brand-600 hover:underline">Encomendas</Link>}
      />

      <form onSubmit={submeter} className="grid gap-3 rounded-xl border border-zinc-200 bg-white p-4 sm:grid-cols-2 lg:grid-cols-4 dark:border-zinc-800 dark:bg-zinc-900">
        <div>
          <label className={labelCls} htmlFor="d-codigo">Código</label>
          <input id="d-codigo" className={`${inputCls} uppercase`} placeholder="Vazio = gerar (ex.: LT-8K3QX)" value={codigo}
            onChange={(e) => setCodigo(e.target.value.toUpperCase().replace(/\s/g, ''))} maxLength={40} />
        </div>
        <div>
          <span className={labelCls}>Desconto</span>
          <div className="flex gap-2">
            <input className={inputCls} inputMode="decimal" placeholder={percentagem ? '10' : '8,00'} value={valor} onChange={(e) => setValor(e.target.value)} aria-label="Valor do desconto" />
            <div className="flex shrink-0 overflow-hidden rounded-lg border border-zinc-300 dark:border-zinc-700" role="radiogroup" aria-label="Tipo de desconto">
              {([false, true] as const).map((p) => (
                <button key={String(p)} type="button" role="radio" aria-checked={percentagem === p} onClick={() => setPercentagem(p)}
                  className={`min-h-11 px-3 text-sm font-semibold ${percentagem === p ? 'bg-brand-600 text-white' : 'bg-white text-zinc-600 dark:bg-zinc-950 dark:text-zinc-300'}`}>
                  {p ? '%' : '€'}
                </button>
              ))}
            </div>
          </div>
        </div>
        <div>
          <span className={labelCls}>Utilizações</span>
          <label className="flex min-h-11 items-center gap-2 text-sm">
            <input type="checkbox" checked={unico} onChange={(e) => setUnico(e.target.checked)} className="h-4 w-4" />
            Uso único
          </label>
          {!unico && (
            <input className={`${inputCls} mt-1`} inputMode="numeric" placeholder="Vazio = sem limite" value={usos} onChange={(e) => setUsos(e.target.value)} aria-label="Número máximo de utilizações" />
          )}
        </div>
        <div>
          <label className={labelCls} htmlFor="d-validade">Válido até (opcional)</label>
          <input id="d-validade" type="date" className={inputCls} value={validoAte} onChange={(e) => setValidoAte(e.target.value)} />
        </div>
        <div>
          <label className={labelCls} htmlFor="d-minimo">Compra mínima € (opcional)</label>
          <input id="d-minimo" className={inputCls} inputMode="decimal" placeholder="Sem mínimo" value={minimo} onChange={(e) => setMinimo(e.target.value)} />
        </div>
        <div className="sm:col-span-2">
          <label className={labelCls} htmlFor="d-nota">Nota interna (o cliente não vê)</label>
          <input id="d-nota" className={inputCls} placeholder="Ex.: cliente do iPhone 13" value={nota} onChange={(e) => setNota(e.target.value)} maxLength={200} />
        </div>
        <div className="flex items-end">
          <Button type="submit" className="w-full" leftIcon={<TicketPercent size={16} />} loading={criar.isPending}>Criar código</Button>
        </div>
      </form>

      {lista.isLoading ? (
        <SkeletonTable columns={4} rows={3} />
      ) : lista.isError ? (
        <p className="text-sm text-rose-600">{apiErrorMessage(lista.error)}</p>
      ) : (lista.data ?? []).length === 0 ? (
        <EmptyState icon={TicketPercent} title="Sem códigos" description="Cria um código acima e dá-o ao cliente." />
      ) : (
        <ul className="space-y-2">{lista.data!.map((c) => <Linha key={c.id} c={c} />)}</ul>
      )}
    </div>
  );
}

function Linha({ c }: { c: CodigoDesconto }) {
  const qc = useQueryClient();
  const confirm = useConfirm();
  const refrescar = () => qc.invalidateQueries({ queryKey: ['loja', 'descontos'] });
  const ativar = useMutation({
    mutationFn: (ativo: boolean) => descontosApi.ativar(c.id, ativo),
    onSuccess: refrescar,
    onError: (err) => toast.fromError(err, 'Não foi possível mudar o código.'),
  });
  const apagar = useMutation({
    mutationFn: () => descontosApi.apagar(c.id),
    onSuccess: () => { refrescar(); toast.success(`Código ${c.codigo} apagado`); },
    onError: (err) => toast.fromError(err, 'Não foi possível apagar.'),
  });
  const pedirApagar = async () => {
    if (await confirm({ title: `Apagar ${c.codigo}?`, description: 'Só se apaga um código que nunca foi usado.', confirmLabel: 'Apagar', destructive: true })) apagar.mutate();
  };
  const copiar = () => navigator.clipboard?.writeText(c.codigo).then(() => toast.success('Código copiado', c.codigo), () => undefined);

  return (
    <li className="flex flex-wrap items-center gap-x-4 gap-y-2 rounded-xl border border-zinc-200 bg-white p-3 text-sm dark:border-zinc-800 dark:bg-zinc-900">
      <button type="button" onClick={copiar} className="flex items-center gap-1.5 font-mono text-base font-bold tracking-wide hover:text-brand-600" title="Copiar">
        {c.codigo}<Copy size={14} className="text-zinc-400" />
      </button>
      <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${COR[c.estado]}`}>{c.estado}</span>
      <span className="font-medium">{c.percentagem ? `${c.valor} %` : euro(c.valor)}</span>
      <span className="text-zinc-500">
        {c.utilizacoesMax === 1 ? `Uso único${c.utilizacoes ? ' · usado' : ''}` : `${c.utilizacoes}${c.utilizacoesMax ? ` / ${c.utilizacoesMax}` : ''} utilizações`}
        {c.validoAte && ` · até ${new Date(`${c.validoAte}T12:00:00`).toLocaleDateString('pt-PT')}`}
        {c.minimo && ` · mínimo ${euro(c.minimo)}`}
      </span>
      {c.nota && <span className="italic text-zinc-500">{c.nota}</span>}
      <div className="ml-auto flex gap-1">
        <Button variant="ghost" loading={ativar.isPending} onClick={() => ativar.mutate(!c.ativo)}>{c.ativo ? 'Desativar' : 'Ativar'}</Button>
        {c.utilizacoes === 0 && <Button variant="ghost" aria-label={`Apagar ${c.codigo}`} onClick={pedirApagar}><Trash2 size={15} /></Button>}
      </div>
    </li>
  );
}
