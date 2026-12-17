import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, FileText, Lock, Plus, Save, ShoppingCart, Trash2 } from 'lucide-react';
import { AutosaveStatus, BackButton, Button, PageHeader, SectionCard, SkeletonCard } from '../../components/ui';
import { useAutosave } from '../../lib/useAutosave';
import { apiErrorCode, apiErrorMessage } from '../../lib/errors';
import { toast } from '../../lib/toast';
import { openPdfInNewTab } from '../../lib/downloadPdf';
import { useAuth } from '../../lib/auth/AuthContext';
import { comprasApi } from '../../lib/compras/api';
import { api } from '../../lib/api';
import type { CompraDocumento, CompraDocumentoWrite, CompraLinhaVenda } from '../../lib/compras/types';
import { formatEur, formatPct, lucroPorDefeito, parseDecimal, previewUnidade } from '../../lib/compras/format';
import { fornecedoresApi, REGIME_IVA, REGIME_IVA_LABEL, type Fornecedor } from '../../lib/fornecedores/api';
import { ehPortes, supplierInvoicesApi, type SupplierInvoiceImport } from '../../lib/supplierInvoices/api';
import { inputCls, labelCls } from '../../components/ui/formClasses';
import { VENDA_TIPO } from '../../lib/vendas/types';
import { FaturaMistaCard } from './FaturaMistaCard';

/** Taxa normal de IVA nas vendas (o servidor usa FiscalDefaults.TaxaIvaNormal). */
const TAXA_VENDA = 0.23;

interface LinhaForm {
  key: string;
  id: string | null;
  /** Nº do lote (null = linha nova, recebe nº ao gravar). */
  numero: number | null;
  descricao: string;
  quantidade: string;
  preco: string;
  /** '' = automática pelo regime do fornecedor. */
  taxa: string;
  /** '' = automático (1 € películas/vidros, 5 € resto). */
  lucro: string;
  localizacao: string;
  movimentos: number;
  /** 25/11: compra nova — a linha é despesa (fatura mista): ao registar sai do stock para uma despesa ligada. */
  despesa: boolean;
  /** Sprint 581: SKU do fornecedor e artigo da loja (só leitura — liga-se em Artigos ou sozinho pelo SKU). */
  sku: string;
  artigoNome: string | null;
  /** Sprint 586: unidades deste lote ainda em stock (gravado) — para o botão "Vender". */
  emStock: number;
  /** Sprint 589: vendas deste lote (só leitura). */
  vendas: CompraLinhaVenda[];
  /** 15/12: IMEI (regime da margem). */
  imei: string;
  prep: string;
}

interface DocForm {
  fornecedorId: string;
  data: string;
  numeroFatura: string;
  encomendas: string;
  metodoPagamento: string;
  portes: string;
  portesIva: string;
  total: string;
  notas: string;
  /** 30/11: stock anterior ao início de atividade — sem fatura nem IVA de entrada. */
  stockInicial: boolean;
  /** 15/12: compra a particular — regime da margem. */
  regimeMargem: boolean;
}

const novaLinha = (): LinhaForm => ({
  key: crypto.randomUUID(), id: null, numero: null, descricao: '', quantidade: '1', preco: '', taxa: '', lucro: '', localizacao: '', movimentos: 0, sku: '', artigoNome: null, emStock: 0, vendas: [], despesa: false, imei: '', prep: '',
});

const hoje = () => new Date().toISOString().slice(0, 10);
const num = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','));

function fromDoc(doc: CompraDocumento): { form: DocForm; linhas: LinhaForm[] } {
  return {
    form: {
      fornecedorId: doc.fornecedorId,
      data: doc.data.slice(0, 10),
      numeroFatura: doc.numeroFatura ?? '',
      encomendas: doc.numerosEncomenda.join(', '),
      metodoPagamento: doc.metodoPagamento ?? '',
      portes: doc.portesPagos ? num(doc.portesPagos) : '',
      portesIva: num(doc.portesIva),
      total: num(doc.totalDocumento),
      notas: doc.notas ?? '',
      stockInicial: !!doc.stockInicial,
      regimeMargem: !!doc.regimeMargem,
    },
    linhas: doc.linhas.map((l) => ({
      key: l.id,
      id: l.id,
      numero: l.numero,
      descricao: l.descricao,
      quantidade: String(l.quantidade),
      preco: num(l.precoUnitarioPago),
      taxa: String(Math.round(l.taxaIvaCompra * 100)),
      lucro: num(l.lucroUnitario),
      localizacao: l.localizacao ?? '',
      movimentos: l.quantidadeVendida + l.quantidadeAbatida,
      sku: l.skuFornecedor ?? '',
      artigoNome: l.artigoNome,
      emStock: l.quantidadeEmStock,
      vendas: l.vendas ?? [],
      despesa: false,
      imei: l.imei ?? '',
      prep: l.custoPreparacao ? num(l.custoPreparacao) : '',
    })),
  };
}

/** Sprint 581: unidades num pack pela descrição ("(50pcs)", "50 pcs", "pack of 50", "pack de 50"); 1 se não for pack. */
export function unidadesPorPack(descricao: string): number {
  const m = /\((\d{1,4})\s*(?:pcs|pc|un|unid)\)|\b(\d{1,4})\s*(?:pcs|pieces)\b|\bpack\s*(?:of|de|com)\s*(\d{1,4})\b/i.exec(descricao);
  const n = m ? Number(m[1] ?? m[2] ?? m[3]) : 1;
  return n > 1 && n <= 1000 ? n : 1;
}


/** Fatura lida por IA → rascunho de compra. Linhas de portes passam para o campo Portes. */
function fromImport(x: SupplierInvoiceImport): { form: Partial<DocForm>; linhas: LinhaForm[] } {
  const items = x.items ?? [];
  const portes = items.filter(ehPortes).reduce((s, i) => s + i.lineTotalCents, 0);
  return {
    form: {
      fornecedorId: x.fornecedorId ?? '',
      data: x.documentDate?.slice(0, 10) ?? hoje(),
      numeroFatura: x.documentNumber ?? '',
      portes: portes ? num(portes / 100) : '',
      total: x.totalCents != null ? num(x.totalCents / 100) : '',
      notas: 'Importada de fatura recebida (IA).',
    },
    linhas: items
      .filter((i) => !ehPortes(i))
      .map((i) => {
        // Sprint 581: packs ("Hydrogel Film (50pcs)", "pack de 50") entram em unidades, ao custo de cada uma —
        // 1 pack de 50 a 44,95 € = 50 películas a 0,899 €, para o stock e o lucro baterem certo.
        const qtd = Math.max(1, i.quantity) * unidadesPorPack(i.description);
        return {
          ...novaLinha(),
          descricao: i.description,
          sku: i.sku ?? '',
          quantidade: String(qtd),
          // A IA devolve o total da linha COM IVA → preço unitário pago (c/ IVA).
          // 4 casas decimais (como o servidor): 2,01 € por 2 un. = 1,005 €/un., sem perder o cêntimo.
          preco: num(Math.round((i.lineTotalCents / qtd) * 100) / 10000),
        };
      }),
  };
}

export default function CompraEditor() {
  const { id } = useParams<{ id: string }>();
  const isNew = !id;
  const [params] = useSearchParams();
  const faturaId = isNew ? params.get('fatura') : null;
  const navigate = useNavigate();
  const qc = useQueryClient();
  const isAdmin = useAuth().hasRole('Admin');

  const fornecedores = useQuery({ queryKey: ['fornecedores', false], queryFn: () => fornecedoresApi.list(false) });
  const existente = useQuery({ queryKey: ['compra', id], queryFn: () => comprasApi.get(id!), enabled: !isNew });
  const faturas = useQuery({
    queryKey: ['supplier-invoices-pending'],
    queryFn: () => supplierInvoicesApi.pending(100),
    enabled: !!faturaId,
  });
  const fatura = faturaId ? faturas.data?.find((f) => f.id === faturaId) : undefined;
  const faturaAplicada = useRef(false);

  const [form, setForm] = useState<DocForm>({
    fornecedorId: '', data: hoje(), numeroFatura: '', encomendas: '', metodoPagamento: '', portes: '', portesIva: '', total: '', notas: '', stockInicial: false, regimeMargem: false,
  });
  const [linhas, setLinhas] = useState<LinhaForm[]>([novaLinha()]);
  const [duplicado, setDuplicado] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);

  // Sprint 678: a resposta do autosave não reescreve o formulário (ignorarSync); `rebase` marca o carregado como gravado.
  const ignorarSync = useRef(false);
  const [rebase, setRebase] = useState(0);
  const idsPorKey = useRef(new Map<string, string>());
  useEffect(() => {
    if (!existente.data) return;
    if (ignorarSync.current) { ignorarSync.current = false; return; }
    const s = fromDoc(existente.data);
    setForm(s.form);
    setLinhas(s.linhas.length ? s.linhas : [novaLinha()]);
    idsPorKey.current = new Map();
    setRebase((n) => n + 1);
  }, [existente.data]);

  useEffect(() => {
    if (!fatura || faturaAplicada.current) return;
    faturaAplicada.current = true;
    const s = fromImport(fatura);
    setForm((f) => ({ ...f, ...s.form }));
    if (s.linhas.length) setLinhas(s.linhas);
  }, [fatura]);

  const fornecedor: Fornecedor | undefined = fornecedores.data?.find((f) => f.id === form.fornecedorId);
  const regime = fornecedor?.regimeIva ?? REGIME_IVA.Nacional;
  const semIvaCompra = form.stockInicial || form.regimeMargem;
  const taxaDefeito = !semIvaCompra && regime === REGIME_IVA.Nacional ? TAXA_VENDA : 0;

  const calc = useMemo(() => {
    const porLinha = linhas.map((l) => {
      const preco = parseDecimal(l.preco);
      const qtd = Number(l.quantidade) || 0;
      if (preco == null) return null;
      const taxa = l.taxa === '' ? taxaDefeito : (parseDecimal(l.taxa) ?? 0) / 100;
      const lucro = l.lucro === '' ? lucroPorDefeito(l.descricao) : parseDecimal(l.lucro) ?? 0;
      // 15/12: regime da margem — o IVA é só sobre o lucro (a margem), não sobre o preço todo.
      if (form.regimeMargem) {
        const iva = lucro > 0 ? lucro * TAXA_VENDA : 0;
        return { qtd, total: qtd * preco, ...previewUnidade(preco, 0, lucro, TAXA_VENDA), precoFinalComIva: preco + lucro + iva, ivaAPagarEstado: iva };
      }
      return { qtd, total: qtd * preco, ...previewUnidade(preco, taxa, lucro, TAXA_VENDA) };
    });
    const totalLinhas = porLinha.reduce((s, c) => s + (c?.total ?? 0), 0);
    const portes = parseDecimal(form.portes) ?? 0;
    const totalDoc = parseDecimal(form.total);
    const diferenca = totalDoc == null ? null : Math.round((totalDoc - totalLinhas - portes) * 100) / 100;
    // 20/11 (Bruno): portes divididos por igual pelas unidades; custo total c/ IVA = peças c/ IVA + portes.
    const unidades = porLinha.reduce((s, c) => s + (c?.qtd ?? 0), 0);
    const portesUn = unidades > 0 ? portes / unidades : 0;
    const custoTotalComIva = linhas.reduce((s, l) => {
      const pago = parseDecimal(l.preco); const qtd = Number(l.quantidade) || 0;
      if (pago == null || qtd <= 0) return s;
      const t = (parseDecimal(l.taxa) ?? taxaDefeito * 100) / 100;
      return s + qtd * (t > 0 || semIvaCompra ? pago : pago * 1.23);
    }, 0) + portes;
    return { porLinha, totalLinhas, calculado: totalLinhas + portes, diferenca, portesUn, custoTotalComIva };
  }, [linhas, form.portes, form.total, form.stockInicial, form.regimeMargem, semIvaCompra, taxaDefeito]);

  // Sprint 574: com a fatura registada, o que vem da fatura (fornecedor, data, nºs, portes, total e as linhas)
  // fica bloqueado — é um documento emitido. Lucro, localização, pagamento e notas são nossos e editam-se.
  // Um erro de leitura da IA corrige-se com "Corrigir dados da fatura" (só administrador, fica na auditoria).
  const [corrigir, setCorrigir] = useState(false);
  // 17/12: na compra a particular (margem) o «documento» é a declaração de venda que a LopesTech preenche — corrige-se à vontade.
  const bloqueada = !isNew && !!existente.data && !existente.data.faturaEmFalta && !existente.data.stockInicial
    && !existente.data.regimeMargem && !corrigir;

  // Sprint 586: "Vender" — abre uma venda nova com estes lotes (texto da fatura em português, preço sugerido).
  const paraVender = linhas.filter((l) => l.id && l.emStock > 0);
  // Sprint 589: soma do lucro das vendas deste documento (null se ainda não se vendeu nada).
  // Só conta vendas ENTREGUES (concluídas) — um orçamento ou reparação em curso ainda não é lucro.
  const lucroVendido = linhas.some((l) => l.vendas.some((v) => v.entregue))
    ? linhas.reduce((t, l) => t + l.vendas.filter((v) => v.entregue).reduce((s2, v) => s2 + v.lucro, 0), 0) : null;
  // Sprint 590: o lucro que se está a experimentar na linha é o que segue para a venda — o preço c/ IVA que se vê
  // em "Venda c/ IVA" vai no link (ganha ao preço do artigo) e, se o lucro mudou, a compra grava-se antes de sair.
  async function vender(lotes: [LinhaForm, number][]) {
    if (!isNew) await auto.gravarJa();
    const parte = ([l, q]: [LinhaForm, number]) => {
      const c = calc.porLinha[linhas.indexOf(l)];
      return l.lucro !== '' && c ? `${l.id}:${q}:${Math.round(c.precoFinalComIva * 100)}` : `${l.id}:${q}`;
    };
    navigate(`/vendas/nova?tipo=${VENDA_TIPO.Produto}&lotes=${lotes.map(parte).join(',')}`);
  }

  function buildRequest(ignorarDuplicado: boolean): CompraDocumentoWrite {
    return {
      fornecedorId: form.fornecedorId,
      data: form.data,
      numeroFatura: form.stockInicial ? null : form.numeroFatura.trim() || null,
      stockInicial: form.stockInicial,
      regimeMargem: form.regimeMargem,
      numerosEncomenda: form.encomendas.trim() ? [form.encomendas] : null,
      metodoPagamento: form.metodoPagamento.trim() || null,
      portesPagos: parseDecimal(form.portes) ?? 0,
      portesIva: parseDecimal(form.portesIva),
      totalDocumento: parseDecimal(form.total),
      notas: form.notas.trim() || null,
      ignorarDuplicado,
      corrigirDadosDaFatura: corrigir,
      linhas: linhas
        .filter((l) => l.descricao.trim() || l.preco.trim())
        .map((l) => ({
          id: l.id,
          descricao: l.descricao.trim(),
          quantidade: Number(l.quantidade) || 0,
          precoUnitarioPago: parseDecimal(l.preco) ?? 0,
          taxaIvaCompra: l.taxa === '' ? null : (parseDecimal(l.taxa) ?? 0) / 100,
          lucroUnitario: l.lucro === '' ? null : parseDecimal(l.lucro),
          localizacao: l.localizacao.trim() || null,
          skuFornecedor: l.sku.trim() || null,
          imei: form.regimeMargem ? l.imei.replace(/\D/g, '') || null : null,
          custoPreparacao: form.regimeMargem ? parseDecimal(l.prep) ?? 0 : null,
        })),
    };
  }

  // Sprint 678: compra já registada grava sozinha (lucro, localização, pagamento, notas, linhas de uma fatura em falta).
  // «Corrigir dados da fatura» continua com botão (é uma correção do administrador, fica na auditoria).
  const linhasEnviadas = linhas.filter((l) => l.descricao.trim() || l.preco.trim());
  const validaAuto = !!form.fornecedorId && !!form.data
    && linhasEnviadas.every((l) => l.descricao.trim() && parseDecimal(l.preco) != null && Number(l.quantidade) >= 1) && linhasEnviadas.length > 0;
  const pedidoAuto = { req: isNew || corrigir ? null : buildRequest(false), keys: linhasEnviadas.map((l) => l.key) };
  const auto = useAutosave(pedidoAuto, async ({ req, keys }) => {
    if (!req || !id) return;
    const linhasReq = req.linhas.map((l, i) => ({ ...l, id: l.id ?? idsPorKey.current.get(keys[i]) ?? null }));
    const doc = await comprasApi.update(id, { ...req, linhas: linhasReq });
    const conhecidos = new Set(linhasReq.map((l) => l.id).filter(Boolean));
    const novos = doc.linhas.filter((x) => !conhecidos.has(x.id));
    let k = 0;
    linhasReq.forEach((l, i) => { if (!l.id && novos[k]) idsPorKey.current.set(keys[i], novos[k++].id); });
    setLinhas((ls) => ls.map((l) => (l.id ? l : { ...l, id: idsPorKey.current.get(l.key) ?? null })));
    ignorarSync.current = true;
    qc.setQueryData(['compra', doc.id], doc);
    void qc.invalidateQueries({ queryKey: ['compras'] });
  }, { ativo: !isNew && !corrigir && rebase > 0 && validaAuto, atraso: 900 });
  useEffect(() => {
    if (rebase > 0) auto.reiniciar({ req: buildRequest(false), keys: linhas.filter((l) => l.descricao.trim() || l.preco.trim()).map((l) => l.key) });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rebase]);

  const save = useMutation({
    mutationFn: async (ignorarDuplicado: boolean) => {
      const req = buildRequest(ignorarDuplicado);
      if (!isNew) return comprasApi.update(id!, req);
      const doc = faturaId ? await comprasApi.createFromImport(faturaId, req) : await comprasApi.create(req);
      // 25/11 (fatura mista na aprovação): as linhas marcadas «Despesa» passam já a uma despesa ligada.
      // Liga cada linha marcada à criada com a mesma descrição (cada criada só serve uma vez).
      const livres = [...doc.linhas].sort((a, b) => a.numero - b.numero);
      const ids: string[] = [];
      for (const l of linhas.filter((x) => x.despesa && x.descricao.trim())) {
        const i = livres.findIndex((c) => c.descricao.trim() === l.descricao.trim());
        if (i >= 0) ids.push(livres.splice(i, 1)[0].id);
      }
      if (ids.length === 0) return doc;
      try {
        await api.post(`/compras/${doc.id}/passar-a-despesa`, { linhaIds: ids, categoria: 1 /* Material */, natureza: 0 });
        toast.success('Linhas passadas a despesa', `${ids.length} linha(s) ficaram como despesa desta fatura.`);
        return await comprasApi.get(doc.id);
      } catch (err) {
        toast.fromError(err, 'A compra ficou registada, mas não consegui passar as linhas a despesa — usa «Separar linhas para despesa».');
        return doc;
      }
    },
    onSuccess: (doc) => {
      setDuplicado(null);
      qc.invalidateQueries({ queryKey: ['compras'] });
      if (faturaId) qc.invalidateQueries({ queryKey: ['supplier-invoices-pending'] });
      qc.setQueryData(['compra', doc.id], doc);
      setCorrigir(false);
      toast.success(isNew ? 'Compra registada' : 'Compra atualizada', `${doc.unidades} unidade(s) · ${formatEur(doc.totalCalculado)}`);
      if (isNew) navigate(`/compras/${doc.id}`, { replace: true });
    },
    onError: (err) => {
      if (apiErrorCode(err) === 'compra_duplicada') setDuplicado(apiErrorMessage(err));
      else toast.fromError(err);
    },
  });

  const remove = useMutation({
    mutationFn: () => comprasApi.remove(id!),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['compras'] });
      toast.success('Compra apagada');
      navigate('/compras', { replace: true });
    },
    onError: (err) => toast.fromError(err),
  });

  function setLinha(key: string, patch: Partial<LinhaForm>) {
    setLinhas((ls) => ls.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  }

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    setDuplicado(null);
    if (!isNew && !corrigir) { void auto.gravarJa(); return; }
    save.mutate(false);
  }

  const linhasValidas = linhas.filter((l) => l.descricao.trim() && parseDecimal(l.preco) != null && Number(l.quantidade) >= 1);
  const podeGravar = !!form.fornecedorId && !!form.data && linhasValidas.length > 0 && !save.isPending;

  if (!isNew && existente.isLoading) return <SkeletonCard />;
  if (!isNew && existente.isError) {
    return <p className="text-sm text-rose-600">{apiErrorMessage(existente.error)}</p>;
  }

  return (
    <form onSubmit={onSubmit} className="space-y-4">
      <BackButton to="/compras" label="Compras" />
      <PageHeader
        title={isNew ? 'Nova compra' : `Compra nº ${existente.data?.numero ?? ''} · ${existente.data?.numeroFatura ?? (existente.data?.numerosEncomenda[0] ? `Enc. ${existente.data.numerosEncomenda[0]}` : 'sem referência')}`}
        description="Uma fatura (ou encomenda) do fornecedor. Cada linha é um lote de stock."
        meta={existente.data?.faturaEmFalta && (
          <span className="rounded-full bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-800 dark:bg-amber-950/40 dark:text-amber-300">Fatura em falta</span>
        )}
        actions={
          <>
            {existente.data?.supplierInvoiceImportId && (
              <Button
                type="button"
                variant="secondary"
                leftIcon={<FileText size={15} />}
                onClick={() => openPdfInNewTab(supplierInvoicesApi.pdfPath(existente.data!.supplierInvoiceImportId!)).catch((err) => toast.fromError(err, 'Não foi possível abrir o PDF.'))}
              >
                PDF {existente.data.faturaEmFalta ? 'da encomenda' : 'da fatura'}
              </Button>
            )}
            {!isNew && isAdmin && (
              <Button type="button" variant="dangerSoft" leftIcon={<Trash2 size={15} />} onClick={() => setConfirmDelete(true)}>Apagar</Button>
            )}
            {paraVender.length > 0 && (
              <Button type="button" variant="secondary" leftIcon={<ShoppingCart size={15} />}
                title="Cria uma venda com as linhas desta compra que ainda estão em stock — só falta o preço final"
                onClick={() => vender(paraVender.map((l) => [l, l.emStock]))} disabled={save.isPending}>
                {paraVender.length > 1 || paraVender[0].emStock > 1 ? 'Vender tudo' : 'Vender'}
              </Button>
            )}
            {isNew || corrigir ? (
              <Button type="submit" loading={save.isPending} disabled={!podeGravar} leftIcon={<Save size={15} />}>
                {isNew ? 'Registar compra' : 'Guardar correção'}
              </Button>
            ) : (
              <AutosaveStatus estado={validaAuto ? auto.estado : 'erro'} onTentar={auto.tentarDeNovo}
                erro={validaAuto ? auto.erro : 'Há uma linha incompleta — não guardei'} />
            )}
          </>
        }
      />

      {faturaId && (
        <div className="rounded-xl border border-brand-200 bg-brand-50 p-3 text-sm text-brand-900 dark:border-brand-900/50 dark:bg-brand-950/30 dark:text-brand-200">
          {fatura
            ? <>Preenchido a partir da fatura recebida{fatura.fornecedorName ? <> de <strong>{fatura.fornecedorName}</strong></> : null}. Revê as linhas, o IVA e o fornecedor antes de registar.</>
            : faturas.isLoading ? 'A carregar a fatura recebida…' : 'Esta fatura já não está pendente (foi aprovada ou rejeitada).'}
        </div>
      )}

      {bloqueada && (
        <div className="flex flex-col gap-2 rounded-xl border border-zinc-200 bg-zinc-50 p-3 text-sm text-zinc-700 dark:border-zinc-800 dark:bg-zinc-900 dark:text-zinc-300 sm:flex-row sm:items-center sm:justify-between">
          <span className="flex items-start gap-2">
            <Lock size={16} className="mt-0.5 shrink-0" />
            Fatura {existente.data?.numeroFatura} registada — os dados da fatura não se alteram. Podes mudar o lucro, a localização, o pagamento e as notas.
          </span>
          {isAdmin && (
            <Button type="button" size="sm" variant="ghost" onClick={() => setCorrigir(true)}
              title="Só para quando a leitura automática errou em relação ao PDF">
              Corrigir erro de leitura
            </Button>
          )}
        </div>
      )}
      {corrigir && (
        <div role="alert" className="rounded-xl border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900 dark:border-amber-900/50 dark:bg-amber-950/30 dark:text-amber-200">
          A corrigir os dados da fatura: põe-os exatamente como estão no PDF. Fica registado na auditoria.
          <button type="button" className="ml-2 underline" onClick={() => { setCorrigir(false); existente.refetch(); }}>Cancelar</button>
        </div>
      )}

      {duplicado && (
        <div role="alert" className="flex flex-col gap-2 rounded-xl border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900 dark:border-amber-900/50 dark:bg-amber-950/30 dark:text-amber-200 sm:flex-row sm:items-center sm:justify-between">
          <span className="flex items-start gap-2"><AlertTriangle size={16} className="mt-0.5 shrink-0" />{duplicado} Confirma que não é a mesma fatura.</span>
          <div className="flex flex-wrap gap-2">
            <Button type="button" size="sm" variant="secondary" onClick={() => setDuplicado(null)}>Rever</Button>
            <Button type="button" size="sm" onClick={() => save.mutate(true)} loading={save.isPending}>Gravar mesmo assim</Button>
          </div>
        </div>
      )}

      {confirmDelete && (
        <div role="alert" className="flex flex-col gap-2 rounded-xl border border-rose-300 bg-rose-50 p-3 text-sm text-rose-900 dark:border-rose-900/50 dark:bg-rose-950/30 dark:text-rose-200 sm:flex-row sm:items-center sm:justify-between">
          <span>Apagar este documento e todos os lotes? Só é possível se nada foi vendido.</span>
          <div className="flex flex-wrap gap-2">
            <Button type="button" size="sm" variant="secondary" onClick={() => setConfirmDelete(false)}>Cancelar</Button>
            <Button type="button" size="sm" variant="danger" loading={remove.isPending} onClick={() => remove.mutate()}>Apagar</Button>
          </div>
        </div>
      )}

      <SectionCard title="Documento">
        <label className="mb-3 flex items-start gap-2 rounded-lg border border-zinc-200 bg-zinc-50 p-2.5 text-sm dark:border-zinc-800 dark:bg-zinc-950/50"
          title="Material comprado antes de abrir a atividade: não há fatura com o NIF da empresa nem IVA a deduzir">
          <input type="checkbox" className="mt-0.5" disabled={bloqueada} checked={form.stockInicial}
            onChange={(e) => setForm({ ...form, stockInicial: e.target.checked, regimeMargem: e.target.checked ? false : form.regimeMargem, numeroFatura: e.target.checked ? '' : form.numeroFatura })} />
          <span>
            <span className="font-medium">Stock anterior à atividade (sem fatura)</span>
            <span className="block text-xs text-zinc-500">Comprado antes de abrir o negócio: IVA de compra 0 %, não conta como «compra sem fatura» nem no IVA/IRS. Na venda entregas o IVA todo.</span>
          </span>
        </label>
        {/* 15/12: telemóveis/equipamentos usados comprados a particulares — IVA só sobre a margem (DL 199/96). */}
        <label className={`mb-3 flex items-start gap-2 rounded-lg border p-2.5 text-sm ${form.regimeMargem ? 'border-violet-300 bg-violet-50 dark:border-violet-800 dark:bg-violet-950/30' : 'border-zinc-200 bg-zinc-50 dark:border-zinc-800 dark:bg-zinc-950/50'}`}>
          <input type="checkbox" className="mt-0.5" disabled={bloqueada} checked={form.regimeMargem}
            onChange={(e) => setForm({ ...form, regimeMargem: e.target.checked, stockInicial: e.target.checked ? false : form.stockInicial })} />
          <span>
            <span className="font-medium">Compra a particular — regime da margem (usados)</span>
            <span className="block text-xs text-zinc-500">
              Telemóvel/equipamento usado comprado a uma pessoa (sem fatura). Na venda o IVA é só sobre o lucro: (venda − compra) × 23/123,
              e a fatura sai com «Regime da margem de lucro – Bens em segunda mão» (M13). Prova da compra: declaração de venda assinada
              (nº abaixo) + comprovativo do pagamento. Uma linha por equipamento, com o IMEI.
            </span>
          </span>
        </label>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <label className="block sm:col-span-2">
            <span className={labelCls}>Fornecedor *</span>
            <select disabled={bloqueada} required value={form.fornecedorId} onChange={(e) => setForm({ ...form, fornecedorId: e.target.value })} className={inputCls}>
              <option value="">Escolhe…</option>
              {fornecedores.data?.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
            </select>
            {fornecedor && <span className="mt-1 block text-xs text-zinc-500">{REGIME_IVA_LABEL[regime]}</span>}
          </label>
          <label className="block">
            <span className={labelCls}>Data *</span>
            <input disabled={bloqueada} type="date" required value={form.data} onChange={(e) => setForm({ ...form, data: e.target.value })} className={inputCls} />
          </label>
          <label className="block">
            <span className={labelCls}>Pagamento</span>
            <input value={form.metodoPagamento} onChange={(e) => setForm({ ...form, metodoPagamento: e.target.value })} className={inputCls} placeholder="MB Way, PayPal…" maxLength={50} />
          </label>
          {!form.stockInicial && <label className="block">
            <span className={labelCls}>{form.regimeMargem ? 'Nº da declaração de venda' : 'Nº da fatura'}</span>
            <input disabled={bloqueada} value={form.numeroFatura} onChange={(e) => setForm({ ...form, numeroFatura: e.target.value })} className={inputCls}
              placeholder={form.regimeMargem ? 'ex.: DV-1/2026 (vazio = falta a declaração)' : 'Vazio = fatura em falta'} maxLength={100} />
          </label>}
          <label className="block">
            <span className={labelCls}>Nº encomenda(s)</span>
            <input disabled={bloqueada} value={form.encomendas} onChange={(e) => setForm({ ...form, encomendas: e.target.value })} className={inputCls} placeholder="ex.: 12345" />
          </label>
          <label className="block">
            <span className={labelCls}>Portes pagos (c/ IVA)</span>
            <input disabled={bloqueada} inputMode="decimal" value={form.portes} onChange={(e) => setForm({ ...form, portes: e.target.value })} className={inputCls} placeholder="0,00" />
          </label>
          {!form.stockInicial && <label className="block">
            <span className={labelCls}>IVA dos portes</span>
            <input disabled={bloqueada} inputMode="decimal" value={form.portesIva} onChange={(e) => setForm({ ...form, portesIva: e.target.value })} className={inputCls} placeholder={regime === REGIME_IVA.Nacional ? 'ex.: 0,73' : '0'} />
          </label>}
          <label className="block">
            <span className={labelCls}>Total impresso no documento</span>
            <input disabled={bloqueada} inputMode="decimal" value={form.total} onChange={(e) => setForm({ ...form, total: e.target.value })} className={inputCls} placeholder="Para conferir" />
          </label>
          <label className="block sm:col-span-2 lg:col-span-3">
            <span className={labelCls}>Notas</span>
            <input value={form.notas} onChange={(e) => setForm({ ...form, notas: e.target.value })} className={inputCls} maxLength={2000} />
          </label>
        </div>
      </SectionCard>

      <SectionCard title="Linhas (lotes de stock)">
        <p className="mb-3 text-xs text-zinc-500">
          IVA na compra por defeito: {formatPct(taxaDefeito)}. Sem lucro por defeito: escreve o lucro por unidade (ou o preço no artigo).
          Preço de venda calculado com IVA {formatPct(TAXA_VENDA)}.
        </p>
        <div className="-mx-4 overflow-x-auto px-4">
          <table className="w-full min-w-[56rem] text-sm">
            <thead className="text-left text-xs text-zinc-500">
              <tr>
                <th className="w-14 py-2 pr-2 font-medium">Lote</th>
                <th className="py-2 pr-2 font-medium">Descrição</th>
                <th className="w-16 py-2 pr-2 font-medium">Qtd</th>
                <th className="w-24 py-2 pr-2 font-medium">Preço un. pago</th>
                <th className="w-20 py-2 pr-2 font-medium">IVA %</th>
                <th className="w-20 py-2 pr-2 font-medium">Lucro un.</th>
                <th className="w-28 py-2 pr-2 font-medium">Localização</th>
                <th className="w-24 py-2 pr-2 text-right font-medium">Venda c/ IVA</th>
                <th className="w-24 py-2 pr-2 text-right font-medium">IVA ao Estado</th>
                <th className="w-32" />
              </tr>
            </thead>
            <tbody className="divide-y divide-zinc-100 dark:divide-zinc-800">
              {linhas.map((l, i) => {
                const c = calc.porLinha[i];
                return (
                  // 18/11 (Bruno): como no Excel — faixa de cor nas linhas vendidas (verde) e parcialmente vendidas (âmbar).
                  <tr key={l.key} className={`align-top ${l.movimentos > 0 && l.id ? (l.emStock === 0 ? 'bg-emerald-50/80 shadow-[inset_4px_0_0_#10B981] dark:bg-emerald-950/20' : 'bg-amber-50/70 shadow-[inset_4px_0_0_#F59E0B] dark:bg-amber-950/20') : ''}`}>
                    <td className="py-2 pr-2 pt-4 tabular-nums text-xs text-zinc-500">{l.numero ?? 'novo'}</td>
                    <td className="py-2 pr-2">
                      <input disabled={bloqueada} aria-label="Descrição" value={l.descricao} onChange={(e) => setLinha(l.key, { descricao: e.target.value })} className={inputCls} placeholder="Ecrã Samsung A15" maxLength={500} />
                      <div className="mt-1 flex flex-wrap items-center gap-2">
                        {form.regimeMargem ? (
                          <input aria-label="IMEI" inputMode="numeric" value={l.imei} onChange={(e) => setLinha(l.key, { imei: e.target.value })}
                            className={`${inputCls} min-h-8 w-44 py-1 font-mono text-xs`} placeholder="IMEI (*#06#)" maxLength={20} />
                        ) : null}
                        {form.regimeMargem && (
                          <input aria-label="Peças gastas a preparar (€ sem IVA)" inputMode="decimal" value={l.prep} onChange={(e) => setLinha(l.key, { prep: e.target.value })}
                            className={`${inputCls} min-h-8 w-48 py-1 text-xs`} placeholder="Peças da reparação € s/ IVA"
                            title="Bateria, vidro… que gastaste a preparar este equipamento (sem IVA). Conta no lucro; não entra na margem do IVA." />
                        )}
                        {form.regimeMargem ? null : (
                          <input aria-label="SKU do fornecedor" value={l.sku} onChange={(e) => setLinha(l.key, { sku: e.target.value })}
                            className={`${inputCls} min-h-8 w-36 py-1 text-xs`} placeholder="SKU do fornecedor" maxLength={64} />
                        )}
                        {form.regimeMargem && <span className="rounded-full bg-violet-100 px-2 py-0.5 text-[11px] font-semibold text-violet-800 dark:bg-violet-950/50 dark:text-violet-300">Margem</span>}
                        {l.artigoNome && <span className="rounded-full bg-brand-50 px-2 py-0.5 text-[11px] font-medium text-brand-700 dark:bg-brand-950/40 dark:text-brand-300" title="Artigo da loja deste lote">{l.artigoNome}</span>}
                        {isNew && (
                          <label className={`inline-flex min-h-8 cursor-pointer items-center gap-1.5 rounded-md px-2 text-xs font-medium ${l.despesa ? 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/40 dark:text-rose-300' : 'text-zinc-500 hover:bg-zinc-100 dark:hover:bg-zinc-800'}`}
                            title="Não é para vender (colas, ferramentas, consumíveis) — ao registar passa a despesa ligada a esta compra">
                            <input type="checkbox" checked={l.despesa} onChange={(e) => setLinha(l.key, { despesa: e.target.checked })} className="h-3.5 w-3.5 accent-rose-600" />
                            Despesa
                          </label>
                        )}
                      </div>
                      {/* Sprint 588: vendido/saído — a linha fica (é a fatura do fornecedor), o stock é que acaba. */}
                      {l.movimentos > 0 && (l.id && l.emStock === 0
                        ? <span className="mt-1 inline-block rounded-full bg-emerald-50 px-2 py-0.5 text-[11px] font-medium text-emerald-700 dark:bg-emerald-950/40 dark:text-emerald-300">Vendido — já não está em stock</span>
                        : <span className="mt-1 block text-xs text-zinc-500">{l.movimentos} já saíram do stock · {l.emStock} em stock</span>)}
                      {/* Sprint 589: em que venda saiu e o lucro que deu de facto (ao preço a que se vendeu). */}
                      {l.vendas.map((v) => (
                        <Link key={`${v.vendaId}-${v.quantidade}`} to={`/vendas/${v.vendaId}`}
                          className="mt-1 flex flex-wrap items-center gap-x-1.5 text-xs text-zinc-600 hover:text-brand-700 dark:text-zinc-300">
                          <span className="font-medium text-brand-700 underline-offset-2 hover:underline dark:text-brand-300">Venda #{v.numero}</span>
                          <span>· {new Date(v.data).toLocaleDateString('pt-PT')}{v.fatura ? ` · ${v.fatura}` : ''}</span>
                          <span>· {v.quantidade} un. por {formatEur(v.totalComIva)}</span>
                          <span className={`font-semibold ${v.lucro >= 0 ? 'text-emerald-700 dark:text-emerald-400' : 'text-red-600'}`}>· lucro {formatEur(v.lucro)}</span>
                          {!v.entregue && <span className="text-amber-700 dark:text-amber-400">(ainda não entregue)</span>}
                        </Link>
                      ))}
                    </td>
                    <td className="py-2 pr-2"><input disabled={bloqueada} aria-label="Quantidade" inputMode="numeric" value={l.quantidade} onChange={(e) => setLinha(l.key, { quantidade: e.target.value.replace(/\D/g, '') })} className={inputCls} /></td>
                    <td className="py-2 pr-2"><input disabled={bloqueada} aria-label="Preço unitário pago" inputMode="decimal" value={l.preco} onChange={(e) => setLinha(l.key, { preco: e.target.value })} className={inputCls} placeholder="0,00" />
                      {/* Sprint 669: custo sempre com e sem IVA — nacional (pago com IVA) ou UE (0%, autoliquidação → +23% só de referência). */}
                      {(() => {
                        const pago = parseDecimal(l.preco);
                        if (pago == null || pago <= 0) return null;
                        const t = (parseDecimal(l.taxa) ?? taxaDefeito * 100) / 100;
                        const semIva = t > 0 ? pago / (1 + t) : pago;
                        const comIva = t > 0 || semIvaCompra ? pago : pago * 1.23;
                        return <span className="mt-1 block whitespace-nowrap text-[11px] leading-4 text-zinc-500"><strong className="text-xs text-zinc-900 dark:text-zinc-100">{formatEur(comIva)} c/ IVA</strong><br />{formatEur(semIva)} s/ IVA
                          {calc.portesUn > 0 && <><br /><span className="font-semibold text-amber-700 dark:text-amber-300" title="Portes da compra divididos por igual pelas unidades">+ {formatEur(calc.portesUn)} portes = {formatEur(comIva + calc.portesUn)}</span></>}</span>;
                      })()}
                    </td>
                    <td className="py-2 pr-2"><input disabled={bloqueada || semIvaCompra} aria-label="Taxa de IVA" inputMode="decimal" value={l.taxa} onChange={(e) => setLinha(l.key, { taxa: e.target.value })} className={inputCls} placeholder={String(taxaDefeito * 100)} /></td>
                    <td className="py-2 pr-2"><input aria-label="Lucro unitário" inputMode="decimal" value={l.lucro} onChange={(e) => setLinha(l.key, { lucro: e.target.value })} className={inputCls} placeholder={String(lucroPorDefeito(l.descricao))} /></td>
                    <td className="py-2 pr-2"><input aria-label="Localização" value={l.localizacao} onChange={(e) => setLinha(l.key, { localizacao: e.target.value })} className={inputCls} maxLength={100} /></td>
                    <td className="py-2 pr-2 pt-4 text-right tabular-nums">{c ? formatEur(c.precoFinalComIva) : '—'}</td>
                    <td className="py-2 pr-2 pt-4 text-right tabular-nums">{c ? formatEur(c.ivaAPagarEstado) : '—'}</td>
                    <td className="flex gap-1 py-2">
                      {l.id && l.emStock > 0 && (
                        // Sprint 593: vender só este artigo (1 un.) — não é preciso vender a fatura toda.
                        <Button type="button" size="sm" variant="secondary" leftIcon={<ShoppingCart size={14} />}
                          title={`Vender 1 unidade deste artigo (${l.emStock} em stock)`} onClick={() => vender([[l, 1]])} disabled={save.isPending}>
                          Vender
                        </Button>
                      )}
                      <Button
                        type="button"
                        variant="icon"
                        aria-label="Remover linha"
                        title={l.movimentos > 0 ? 'Já tem vendas — não pode ser removida' : 'Remover linha'}
                        disabled={bloqueada || l.movimentos > 0 || linhas.length === 1}
                        onClick={() => setLinhas((ls) => ls.filter((x) => x.key !== l.key))}
                      >
                        <Trash2 size={15} />
                      </Button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        <div className="mt-3 flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
          <Button type="button" variant="secondary" size="sm" leftIcon={<Plus size={15} />} disabled={bloqueada} onClick={() => setLinhas((ls) => [...ls, novaLinha()])}>
            Adicionar linha
          </Button>
          <dl className="grid grid-cols-[auto_auto] gap-x-6 gap-y-1 text-sm tabular-nums">
            <dt className="text-zinc-500">Artigos</dt><dd className="text-right">{formatEur(calc.totalLinhas)}</dd>
            <dt className="text-zinc-500">+ Portes</dt><dd className="text-right">{formatEur(parseDecimal(form.portes) ?? 0)}</dd>
            <dt className="font-medium">Total calculado</dt><dd className="text-right font-medium">{formatEur(calc.calculado)}</dd>
            <dt className="font-medium" title="Peças com IVA (nas compras UE, +23% de referência) mais os portes">Custo total c/ IVA</dt><dd className="text-right font-semibold">{formatEur(calc.custoTotalComIva)}</dd>
            {lucroVendido != null && <><dt className="text-emerald-700 dark:text-emerald-400">Lucro real do que já vendeste</dt><dd className="text-right font-semibold text-emerald-700 dark:text-emerald-400">{formatEur(lucroVendido)}</dd></>}
            {calc.diferenca != null && (
              <>
                <dt className="text-zinc-500">Diferença p/ documento</dt>
                <dd className={`text-right ${Math.abs(calc.diferenca) > 0.01 ? 'font-medium text-rose-600' : 'text-emerald-600'}`}>
                  {Math.abs(calc.diferenca) > 0.01 ? formatEur(calc.diferenca) : 'Confere ✓'}
                </dd>
              </>
            )}
          </dl>
        </div>
      </SectionCard>

      {!isNew && existente.data && <FaturaMistaCard compra={existente.data} isAdmin={isAdmin} />}
    </form>
  );
}
