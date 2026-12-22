import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Eye, FileText, Mail, PackageCheck, Send, Truck } from 'lucide-react';
import { Button, EmptyState, PageHeader, SkeletonTable } from '../../components/ui';
import { useConfirm } from '../../components/ConfirmDialog';
import Modal from '../../components/Modal';
import { apiErrorMessage } from '../../lib/errors';
import { toast } from '../../lib/toast';
import { euro } from '../../lib/loja/api';
import { openPdfInNewTab } from '../../lib/downloadPdf';
import { moloniApi } from '../../lib/moloni/api';
import { visitasApi } from '../../lib/loja/visitas';
import { Percurso } from './visitasUi';
import { ENCOMENDA_ESTADO_LABEL, EncomendaEstado, encomendasApi, linkCtt, type Encomenda } from '../../lib/loja/encomendas';

const COR: Record<EncomendaEstado, string> = {
  0: 'bg-zinc-100 text-zinc-600', 1: 'bg-amber-100 text-amber-800', 2: 'bg-sky-100 text-sky-800', 3: 'bg-indigo-100 text-indigo-800',
  4: 'bg-emerald-100 text-emerald-800', 5: 'bg-rose-100 text-rose-700', 6: 'bg-zinc-100 text-zinc-500',
};

/** 15/12: o que o cliente fez no site até encomendar (as visitas do mesmo navegador). */
function PercursoNoSite({ referencia }: { referencia: string }) {
  const [aberto, setAberto] = useState(false);
  const q = useQuery({ queryKey: ['loja', 'visitas', 'encomenda', referencia], queryFn: () => visitasApi.daEncomenda(referencia), enabled: aberto });
  return (
    <div className="mt-2 text-sm">
      <button type="button" className="text-brand-600 hover:underline" aria-expanded={aberto} onClick={() => setAberto((v) => !v)}>
        {aberto ? 'Esconder o percurso no site' : 'Ver o percurso no site (páginas, tempo, carrinho)'}
      </button>
      {aberto && (q.isLoading ? <p className="mt-1 text-zinc-500">A carregar…</p>
        : q.isError ? <p className="mt-1 text-rose-600">{apiErrorMessage(q.error)}</p>
        : !q.data?.length ? <p className="mt-1 text-zinc-500">Sem visitas ligadas a esta encomenda (encomendas anteriores a 23/11 ou navegador que bloqueou a medição).</p>
        : q.data.map((s, i) => (
          <div key={s} className="mt-2">
            <p className="text-xs font-medium text-zinc-500">{i === 0 ? 'Visita da encomenda (mais recente)' : `Visita anterior ${i}`}</p>
            <Percurso sessao={s} />
          </div>
        )))}
    </div>
  );
}

const data = (iso: string | null) => (iso ? new Date(iso).toLocaleString('pt-PT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) : '');

/**
 * Sprint 656: encomendas pagas no site. Paga → a venda já existe (o stock saiu) e fica por faturar; aqui preparas,
 * envias pelos CTT (com o nº de seguimento, o cliente recebe email) e marcas entregue.
 */
export default function Encomendas() {
  const [todas, setTodas] = useState(false);
  const lista = useQuery({ queryKey: ['loja', 'encomendas'], queryFn: encomendasApi.list, refetchInterval: 60_000 });
  const itens = (lista.data ?? []).filter((e) => todas || (e.estado !== EncomendaEstado.Expirada && e.estado !== EncomendaEstado.AguardaPagamento));
  const porTratar = (lista.data ?? []).filter((e) => e.estado === EncomendaEstado.Paga || e.estado === EncomendaEstado.EmPreparacao).length;

  return (
    <div className="space-y-4">
      <PageHeader
        title="Encomendas da loja"
        description={porTratar > 0 ? `${porTratar} por enviar.` : 'Encomendas pagas em lopestech.pt/loja.'}
        actions={(
          <div className="flex flex-wrap items-center gap-3">
            <EmailsTeste />
            <Link to="/loja/descontos" className="text-sm font-medium text-brand-600 hover:underline">Códigos de desconto</Link>
            <Link to="/loja" className="text-sm font-medium text-brand-600 hover:underline">Produtos</Link>
          </div>
        )}
      />
      <label className="flex items-center gap-2 text-sm text-zinc-600">
        <input type="checkbox" checked={todas} onChange={(e) => setTodas(e.target.checked)} />
        Mostrar também as não pagas (a aguardar e expiradas)
      </label>
      {lista.isLoading ? (
        <SkeletonTable columns={4} rows={3} />
      ) : lista.isError ? (
        <p className="text-sm text-rose-600">{apiErrorMessage(lista.error)}</p>
      ) : itens.length === 0 ? (
        <EmptyState icon={PackageCheck} title="Sem encomendas" description="Quando alguém pagar no site, aparece aqui e recebes um aviso." />
      ) : (
        <ul className="space-y-3">{itens.map((e) => <Cartao key={e.id} e={e} />)}</ul>
      )}
    </div>
  );
}

/** 14/12: manda ao dono os emails que o cliente recebe (com dados de exemplo) para ver como ficam. */
function EmailsTeste() {
  const [aberto, setAberto] = useState(false);
  const [para, setPara] = useState('contacto@lopestech.pt');
  const enviar = useMutation({
    mutationFn: () => encomendasApi.emailsTeste(para.trim() || null),
    onSuccess: (r) => { toast.success(`${r.enviados} emails de teste enviados`, `Para ${r.para}`); setAberto(false); },
    onError: (err) => toast.fromError(err, 'Não foi possível enviar os emails de teste.'),
  });
  if (!aberto) return <Button variant="ghost" leftIcon={<Mail size={15} />} onClick={() => setAberto(true)}>Ver emails do cliente</Button>;
  return (
    <form className="flex flex-wrap items-center gap-2" onSubmit={(ev) => { ev.preventDefault(); enviar.mutate(); }}>
      <input type="email" className="min-h-10 w-60 rounded-lg border border-zinc-200 px-3 text-sm dark:border-zinc-700 dark:bg-zinc-950"
        value={para} onChange={(ev) => setPara(ev.target.value)} aria-label="Enviar os emails de teste para" />
      <Button type="submit" leftIcon={<Send size={15} />} loading={enviar.isPending}>Enviar testes</Button>
      <Button variant="ghost" onClick={() => setAberto(false)}>Fechar</Button>
    </form>
  );
}

/** 22/12: a fatura tal como vai ser emitida — cliente, morada fiscal, linhas, IVA e total — antes de carregar em «Emitir». */
function PreviaFatura({ e, aberto, onClose, onEmitir, emitindo }: {
  e: Encomenda; aberto: boolean; onClose: () => void; onEmitir: () => void; emitindo: boolean;
}) {
  const q = useQuery({ queryKey: ['loja', 'encomendas', e.id, 'previa'], queryFn: () => encomendasApi.previaFatura(e.id), enabled: aberto, staleTime: 0 });
  const p = q.data;
  return (
    <Modal open={aberto} onClose={onClose} wide title={`${p?.documento ?? 'Fatura'} de ${e.referencia} — pré-visualização`}
      footer={(
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={onClose}>Cancelar</Button>
          <Button loading={emitindo} disabled={!p || q.isFetching} onClick={onEmitir}>Emitir {p ? `(${euro(p.total)})` : ''}</Button>
        </div>
      )}>
      {q.isLoading ? <SkeletonTable columns={4} rows={3} />
        : q.isError ? <p className="text-sm text-rose-600">{apiErrorMessage(q.error)}</p>
        : p && (
          <div className="space-y-4 text-sm">
            {p.avisos.length > 0 && (
              <ul className="space-y-1 rounded-lg bg-amber-50 p-3 text-amber-800 dark:bg-amber-900/30 dark:text-amber-200">
                {p.avisos.map((a) => <li key={a} className="flex gap-2"><AlertTriangle size={16} className="mt-0.5 shrink-0" />{a}</li>)}
              </ul>
            )}
            <div className="rounded-lg border border-zinc-200 p-3 dark:border-zinc-700">
              <p className="text-xs font-medium uppercase text-zinc-500">Cliente na fatura</p>
              <p className="font-medium">{p.clienteNome}{p.nif ? ` · NIF ${p.nif}` : ''}</p>
              {p.morada && <p className="text-zinc-600 dark:text-zinc-300">{p.morada}, {p.codigoPostal} {p.localidade}</p>}
              {e.faturacaoMorada && <p className="mt-1 text-xs text-zinc-500">Morada de faturação pedida pelo cliente (a entrega vai para {e.morada}, {e.localidade}).</p>}
            </div>
            <div className="overflow-x-auto">
              <table className="w-full text-left">
                <thead className="text-xs text-zinc-500">
                  <tr><th className="py-1 pr-2 font-medium">Designação</th><th className="px-2 text-right font-medium">Qtd.</th>
                    <th className="px-2 text-right font-medium">Preço c/ IVA</th><th className="px-2 text-right font-medium">IVA</th>
                    <th className="pl-2 text-right font-medium">Total</th></tr>
                </thead>
                <tbody>
                  {p.linhas.map((l, i) => (
                    <tr key={i} className="border-t border-zinc-100 dark:border-zinc-800">
                      <td className="py-1.5 pr-2">{l.descricao}{l.desconto > 0 && <span className="block text-xs text-emerald-700">desconto −{euro(l.desconto)}</span>}</td>
                      <td className="px-2 text-right tabular-nums">{l.quantidade}</td>
                      <td className="px-2 text-right tabular-nums">{euro(l.precoUnitario)}</td>
                      <td className="px-2 text-right tabular-nums">{l.taxa > 0 ? `${l.taxa}%` : `0% (${l.motivoIsencao ?? '—'})`}</td>
                      <td className="pl-2 text-right font-medium tabular-nums">{euro(l.total)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="ml-auto w-full max-w-xs space-y-0.5 tabular-nums">
              <p className="flex justify-between text-zinc-600"><span>Sem IVA</span><span>{euro(p.base)}</span></p>
              <p className="flex justify-between text-zinc-600"><span>IVA</span><span>{euro(p.iva)}</span></p>
              <p className="flex justify-between text-base font-semibold"><span>Total</span><span>{euro(p.total)}</span></p>
              {Math.abs(p.total - e.total) > 0.005 && <p className="text-xs text-rose-600">⚠ Diferente do que o cliente pagou ({euro(e.total)}).</p>}
            </div>
            <p className="text-xs text-zinc-500">
              {p.pagamento ? `Pago por ${p.pagamento}. ` : ''}{p.notas ? `Notas: ${p.notas}. ` : ''}
              Emitida, fica comunicada à AT (só se corrige anulando). O cliente só a recebe quando carregares em «Enviar ao cliente».
              Para mudar uma designação, edita a linha na venda antes de emitir.
            </p>
          </div>
        )}
    </Modal>
  );
}

/** 14/12: fatura da encomenda — rever (22/12: pré-visualização), emitir no Moloni e só depois enviar. */
function Fatura({ e }: { e: Encomenda }) {
  const qc = useQueryClient();
  const [previa, setPrevia] = useState(false);
  const apos = (msg: string) => (r: Encomenda) => {
    qc.invalidateQueries({ queryKey: ['loja', 'encomendas'] });
    toast.success(msg, r.faturaNumero ?? undefined);
  };
  const emitir = useMutation({
    mutationFn: () => encomendasApi.emitirFatura(e.id),
    onSuccess: (r) => { setPrevia(false); apos('Fatura-recibo emitida — revê o PDF e envia')(r); },
    onError: (err) => toast.fromError(err, 'Não foi possível emitir a fatura.'),
  });
  const enviar = useMutation({
    mutationFn: () => encomendasApi.enviarFatura(e.id),
    onSuccess: apos(`Fatura enviada para ${e.email}`),
    onError: (err) => toast.fromError(err, 'Não foi possível enviar a fatura.'),
  });
  const verPdf = () => {
    if (!e.vendaId) return;
    openPdfInNewTab(moloniApi.pdfPath(e.vendaId, 'fatura')).catch((err) => toast.fromError(err, 'Não foi possível abrir o PDF.'));
  };

  if (!e.vendaId || !e.pagaEm || e.estado === EncomendaEstado.Cancelada) return null;
  return (
    <div className="mt-3 flex flex-wrap items-center gap-2 rounded-lg bg-zinc-50 p-2 text-sm dark:bg-zinc-800/50">
      <FileText size={16} className="text-zinc-500" />
      {!e.faturaNumero ? (
        <>
          <span className="text-zinc-600 dark:text-zinc-300">Fatura por emitir · {e.nif ? `NIF ${e.nif}` : 'consumidor final'}</span>
          <Button className="ml-auto" leftIcon={<Eye size={15} />} onClick={() => setPrevia(true)}>Ver e emitir fatura</Button>
          <PreviaFatura e={e} aberto={previa} onClose={() => setPrevia(false)} onEmitir={() => emitir.mutate()} emitindo={emitir.isPending} />
        </>
      ) : (
        <>
          <span className="font-medium">{e.faturaNumero}</span>
          <span className="text-zinc-500">{e.faturaEnviadaEm ? `enviada ao cliente ${data(e.faturaEnviadaEm)}` : 'ainda não enviada ao cliente'}</span>
          <div className="ml-auto flex gap-2">
            <Button variant="secondary" onClick={verPdf}>Ver PDF</Button>
            <Button variant={e.faturaEnviadaEm ? 'ghost' : 'primary'} leftIcon={<Send size={15} />} loading={enviar.isPending} onClick={() => enviar.mutate()}>
              {e.faturaEnviadaEm ? 'Reenviar' : 'Enviar ao cliente'}
            </Button>
          </div>
        </>
      )}
    </div>
  );
}

/** 22/12: o nº dos CTT à vista depois de enviada (com o link de seguimento); enquanto «Enviada» dá para o pôr ou corrigir. */
function Seguimento({ e, valor, setValor, guardar, aGuardar }: {
  e: Encomenda; valor: string; setValor: (v: string) => void; guardar: () => void; aGuardar: boolean;
}) {
  const [editar, setEditar] = useState(false);
  if (e.estado !== EncomendaEstado.Enviada && e.estado !== EncomendaEstado.Entregue) return null;
  const podeEditar = e.estado === EncomendaEstado.Enviada;
  return (
    <div className="mt-3 flex flex-wrap items-center gap-2 rounded-lg bg-zinc-50 p-2 text-sm dark:bg-zinc-800/50">
      <Truck size={16} className="text-zinc-500" />
      {editar || (!e.numeroSeguimento && podeEditar) ? (
        <>
          <input className="min-h-9 rounded-lg border border-zinc-200 px-3 text-sm dark:border-zinc-700 dark:bg-zinc-950" placeholder="Código CTT (ex.: RR123456785PT)"
            value={valor} onChange={(ev) => setValor(ev.target.value)} aria-label="Número de seguimento" />
          <Button variant="secondary" loading={aGuardar} disabled={!valor.trim() || valor.trim() === e.numeroSeguimento}
            onClick={() => { guardar(); setEditar(false); }}>Guardar e avisar o cliente</Button>
          {editar && <Button variant="ghost" onClick={() => { setValor(e.numeroSeguimento ?? ''); setEditar(false); }}>Cancelar</Button>}
          {!e.numeroSeguimento && <span className="text-amber-700">Sem código CTT — o cliente não consegue seguir a encomenda.</span>}
        </>
      ) : e.numeroSeguimento ? (
        <>
          <span className="text-zinc-600 dark:text-zinc-300">CTT</span>
          <a className="font-medium text-brand-600 hover:underline" href={linkCtt(e.numeroSeguimento)} target="_blank" rel="noreferrer">{e.numeroSeguimento}</a>
          {podeEditar && <Button variant="ghost" className="ml-auto" onClick={() => setEditar(true)}>Corrigir</Button>}
        </>
      ) : (
        <span className="text-zinc-500">Enviada sem código CTT.</span>
      )}
    </div>
  );
}

function Cartao({ e }: { e: Encomenda }) {
  const qc = useQueryClient();
  const confirm = useConfirm();
  const [seguimento, setSeguimento] = useState(e.numeroSeguimento ?? '');
  const mudar = useMutation({
    mutationFn: (estado: EncomendaEstado) => encomendasApi.mudarEstado(e.id, estado, seguimento.trim() || null),
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ['loja', 'encomendas'] });
      toast.success(`${r.referencia}: ${ENCOMENDA_ESTADO_LABEL[r.estado]}`);
    },
    onError: (err) => toast.fromError(err, 'Não foi possível mudar o estado.'),
  });
  const cancelar = async () => {
    if (await confirm({
      title: `Cancelar ${e.referencia}?`,
      description: 'A venda é cancelada e o stock volta. O reembolso do pagamento faz-se no backoffice do ifthenpay.',
      confirmLabel: 'Cancelar encomenda',
      destructive: true,
    })) mudar.mutate(EncomendaEstado.Cancelada);
  };

  return (
    <li className="rounded-xl border border-zinc-200 bg-white p-4 dark:border-zinc-800 dark:bg-zinc-900">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-semibold">{e.referencia}</span>
        <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${COR[e.estado]}`}>{ENCOMENDA_ESTADO_LABEL[e.estado]}</span>
        <span className="ml-auto font-semibold tabular-nums">{euro(e.total)}</span>
      </div>
      {e.problema && (
        <p className="mt-2 flex items-start gap-2 rounded-lg bg-rose-50 p-2 text-sm text-rose-700"><AlertTriangle size={16} className="mt-0.5 shrink-0" />{e.problema}</p>
      )}
      <div className="mt-3 grid gap-3 text-sm sm:grid-cols-2">
        <div>
          <p className="font-medium">{e.nome}</p>
          <p className="text-zinc-600">{e.telefone} · {e.email}{e.nif ? ` · NIF ${e.nif}` : ''}</p>
          <p className="text-zinc-600">{e.faturacaoMorada ? 'Entrega: ' : ''}{e.morada}, {e.codigoPostal} {e.localidade}</p>
          {e.faturacaoMorada && (
            <p className="text-zinc-600">
              Faturação: {e.faturacaoNome ?? e.nome}, {e.faturacaoMorada}, {e.faturacaoCodigoPostal} {e.faturacaoLocalidade}
            </p>
          )}
          {e.notas && <p className="mt-1 italic text-zinc-500">«{e.notas}»</p>}
        </div>
        <ul className="space-y-0.5">
          {e.linhas.map((l) => <li key={l.produtoLojaId}>{l.quantidade}× {l.titulo} <span className="text-zinc-500">{euro(l.precoUnitario)}</span></li>)}
          {e.desconto > 0 && <li className="text-emerald-700">Desconto{e.codigoDesconto ? ` (${e.codigoDesconto})` : ''}: −{euro(e.desconto)}</li>}
          <li className="text-zinc-500">Envio {e.transportadora}: {euro(e.portes)}</li>
        </ul>
      </div>
      <p className="mt-2 text-xs text-zinc-500">
        Criada {data(e.criadaEm)}{e.pagaEm ? ` · paga ${data(e.pagaEm)}` : ''}{e.enviadaEm ? ` · enviada ${data(e.enviadaEm)}` : ''}{e.entregueEm ? ` · entregue ${data(e.entregueEm)}` : ''}
        {e.metodoPagamento && ` · ${e.metodoPagamento === 'mbway' ? 'MB WAY' : e.metodoPagamento === 'mb' ? 'Multibanco' : 'cartão'}`}
        {e.vendaId && <> · <Link className="text-brand-600 hover:underline" to={`/vendas/${e.vendaId}`}>ver venda</Link></>}
      </p>
      <PercursoNoSite referencia={e.referencia} />
      <Seguimento e={e} valor={seguimento} setValor={setSeguimento} aGuardar={mudar.isPending}
        guardar={() => mudar.mutate(EncomendaEstado.Enviada)} />
      <Fatura e={e} />
      {(e.estado === EncomendaEstado.Paga || e.estado === EncomendaEstado.EmPreparacao || e.estado === EncomendaEstado.Enviada) && (
        <div className="mt-3 flex flex-wrap items-center gap-2">
          {e.estado === EncomendaEstado.Paga && <Button variant="secondary" loading={mudar.isPending} onClick={() => mudar.mutate(EncomendaEstado.EmPreparacao)}>A preparar</Button>}
          {e.estado !== EncomendaEstado.Enviada ? (
            <>
              <input className="min-h-10 rounded-lg border border-zinc-200 px-3 text-sm dark:border-zinc-700 dark:bg-zinc-950" placeholder="Código CTT (ex.: RR123456785PT)"
                value={seguimento} onChange={(ev) => setSeguimento(ev.target.value)} aria-label="Número de seguimento" />
              <Button leftIcon={<Truck size={15} />} loading={mudar.isPending} onClick={() => mudar.mutate(EncomendaEstado.Enviada)}>Enviada</Button>
            </>
          ) : (
            <Button leftIcon={<PackageCheck size={15} />} loading={mudar.isPending} onClick={() => mudar.mutate(EncomendaEstado.Entregue)}>Entregue</Button>
          )}
          {e.estado !== EncomendaEstado.Enviada && <Button variant="ghost" onClick={cancelar}>Cancelar</Button>}
        </div>
      )}
    </li>
  );
}
