import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Download, ExternalLink, Globe, ImagePlus, Loader2, Plus, Save, Sparkles, Trash2, X } from 'lucide-react';
import { AutosaveStatus, Button, SectionCard, SkeletonCard } from '../../components/ui';
import { useAutosave } from '../../lib/useAutosave';
import { useConfirm } from '../../components/ConfirmDialog';
import { apiErrorMessage } from '../../lib/errors';
import { toast } from '../../lib/toast';
import { artigosApi } from '../../lib/artigos/api';
import type { Artigo } from '../../lib/artigos/types';
import {
  CATEGORIA_LABEL,
  DISPONIBILIDADE_LABEL,
  ESTADO_LABEL,
  GRAU_LABEL,
  LojaCategoria,
  LojaEstado,
  LojaOrigem,
  LojaRegimeIva,
  QUALIDADES_PECA,
  euro,
  lojaApi,
  type GuardarProdutoLoja,
  type LojaDisponibilidade,
  type LojaGrau,
  type ProdutoLoja,
} from '../../lib/loja/api';

const VAZIO: GuardarProdutoLoja = {
  titulo: '', marca: '', modelo: null, categoria: LojaCategoria.Smartphones, estado: LojaEstado.Recondicionado, grau: null,
  garantiaMeses: 36, regimeIva: LojaRegimeIva.Normal, origem: LojaOrigem.Proprio, fornecedorId: null, disponibilidade: null,
  preco: 0, custo: null, cor: null, ramGb: null, armazenamentoGb: null, descricao: null, specs: [], slug: null, seoTitulo: null, seoDescricao: null,
  precoAnterior: null, unidades: null, artigoId: null,
};

function paraForm(p: ProdutoLoja): GuardarProdutoLoja {
  return {
    titulo: p.titulo, marca: p.marca, modelo: p.modelo, categoria: p.categoria, estado: p.estado, grau: p.grau,
    garantiaMeses: p.garantiaMeses, regimeIva: p.regimeIva, origem: p.origem, fornecedorId: p.fornecedorId,
    disponibilidade: p.disponibilidade, preco: p.preco, custo: p.custo, cor: p.cor, ramGb: p.ramGb,
    armazenamentoGb: p.armazenamentoGb, descricao: p.descricao, specs: p.specs, slug: p.slug, seoTitulo: p.seoTitulo, seoDescricao: p.seoDescricao,
    precoAnterior: p.precoAnterior ?? null, unidades: p.unidades ?? null, artigoId: p.artigoId ?? null,
    precoProprio: p.precoProprio ?? false,
    qualidade: p.qualidade ?? null,
    bateriaSaudePct: p.bateriaSaudePct ?? null,
    bateriaNova: p.bateriaNova ?? false,
    oferta: p.oferta ?? null,
  };
}

/** Igual ao servidor: normal = IVA incluído (23/123); margem = IVA só sobre (venda − compra). */
function estimar(f: GuardarProdutoLoja): { iva: number; lucro: number | null } {
  const r = (v: number) => Math.round(v * 100) / 100;
  if (f.regimeIva === LojaRegimeIva.Margem) {
    if (f.custo == null) return { iva: 0, lucro: null };
    const margem = f.preco - f.custo;
    const iva = margem > 0 ? r((margem * 0.23) / 1.23) : 0;
    return { iva, lucro: r(margem - iva) };
  }
  const iva = r((f.preco * 0.23) / 1.23);
  return { iva, lucro: f.custo == null ? null : r(f.preco - iva - f.custo) };
}

const segundaMao = (e: LojaEstado) => e === LojaEstado.Recondicionado || e === LojaEstado.Usado;
const input =
  'w-full min-h-11 rounded-lg border border-zinc-200 bg-white px-3 text-base outline-none focus:border-brand-400 focus:ring-2 focus:ring-brand-100 dark:border-zinc-700 dark:bg-zinc-950 sm:text-sm';

function Campo({ label, hint, children }: { label: string; hint?: ReactNode; children: ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="font-medium text-zinc-700 dark:text-zinc-300">{label}</span>
      <span className="mt-1 block">{children}</span>
      {hint && <span className="mt-1 block text-xs text-zinc-500">{hint}</span>}
    </label>
  );
}

const numOuNull = (v: string) => (v.trim() === '' ? null : Number(v.replace(',', '.')));

/**
 * 19/11: campo de euros que guarda o texto enquanto se escreve. Antes o valor era o número: ao escrever «14.»
 * ficava 14 e o ponto desaparecia — «14.90» virava 1490 €. Só volta a ler o número de fora quando muda lá.
 */
function CampoEuros({ value, onChange, disabled, ariaLabel }: {
  value: number | null; onChange: (v: number | null) => void; disabled?: boolean; ariaLabel?: string;
}) {
  const fmt = (n: number | null) => (n == null || n === 0 ? '' : n.toFixed(2).replace('.', ','));
  const [txt, setTxt] = useState(fmt(value));
  const ultimo = useRef(value);
  useEffect(() => {
    if (value !== ultimo.current) { ultimo.current = value; setTxt(fmt(value)); }
  }, [value]);
  return (
    <input className={input} inputMode="decimal" disabled={disabled} aria-label={ariaLabel} value={txt} placeholder="0,00"
      onChange={(e) => {
        const t = e.target.value.replace(/[^\d.,]/g, '');
        setTxt(t);
        const n = numOuNull(t);
        const v = n == null || Number.isNaN(n) ? null : Math.round(n * 100) / 100;
        ultimo.current = v;
        onChange(v);
      }} />
  );
}

/** 19/11: a categoria do artigo (Películas, Peças…) diz a categoria da loja — antes vinha sempre a do formulário. */
function categoriaDoArtigo(cat: string | null | undefined, atual: LojaCategoria): LojaCategoria {
  // 15/12: um equipamento (telemóvel, computador…) ligado a um artigo do stock continua equipamento — o artigo de um
  // telemóvel comprado sem fatura vinha na categoria «Peças» e o iPhone passou para /loja/pecas.
  // 18/12: idem para Peças — um conector ou joystick ligado a um artigo «Acessórios» passava para Acessórios.
  if (atual === LojaCategoria.Smartphones || atual === LojaCategoria.Computadores || atual === LojaCategoria.Tablets || atual === LojaCategoria.Consolas
    || atual === LojaCategoria.Pecas) return atual;
  const c = (cat ?? '').toLowerCase();
  if (/pel[ií]cul|capa|carregador|cabo|acess|protetor|suporte|powerbank|auricular/.test(c)) return LojaCategoria.Acessorios;
  if (/pe[cç]a|bateria|ecr[aã]|flex/.test(c)) return LojaCategoria.Pecas;
  return atual;
}

/** Sprint 655: copia do artigo o que a loja mostra (o servidor faz o mesmo — isto é só para o formulário já ficar certo). */
function doArtigo(s: GuardarProdutoLoja, a: Artigo): GuardarProdutoLoja {
  return {
    ...s,
    artigoId: a.id,
    origem: LojaOrigem.Proprio,
    disponibilidade: null,
    preco: (a.precoEfetivoCents ?? 0) / 100,
    unidades: Math.max(0, a.stock),
    custo: a.custoUnitarioSemIva ?? s.custo,
    titulo: s.titulo || (a.nomeFatura ?? a.nome),
  };
}

/** Sprint 655: escolher o artigo do stock que este produto vende. */
function ArtigoDoStock({ artigoId, artigos, onEscolher, onDesligar }: {
  artigoId: string | null | undefined;
  artigos: Artigo[];
  onEscolher: (a: Artigo) => void;
  onDesligar: () => void;
}) {
  const [q, setQ] = useState('');
  // 17/12: o bloco fica dentro de um <label> (Campo) — um clique em qualquer sítio dele «carregava» no primeiro botão
  // (Desligar) e o produto perdia a ligação ao stock. Agora o clique no bloco não passa ao botão e desligar pede confirmação.
  const [confirmar, setConfirmar] = useState(false);
  const ligado = artigos.find((a) => a.id === artigoId);
  if (artigoId) {
    return (
      <div className="flex flex-wrap items-center gap-2 rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm dark:border-emerald-900 dark:bg-emerald-950/40"
        onClick={(e) => e.preventDefault()}>
        <span className="font-medium text-emerald-800 dark:text-emerald-200">
          {ligado ? `Artigo nº ${ligado.numero} · ${ligado.nomeFatura ?? ligado.nome}` : 'Artigo ligado'}
        </span>
        {ligado && <span className="text-emerald-700 dark:text-emerald-300">{ligado.stock} em stock · {euro((ligado.precoEfetivoCents ?? 0) / 100)}</span>}
        {!confirmar ? (
          <button type="button" className="ml-auto text-xs font-semibold text-zinc-600 underline dark:text-zinc-300"
            onClick={(e) => { e.stopPropagation(); setConfirmar(true); }}>Desligar</button>
        ) : (
          <span className="ml-auto flex items-center gap-2 text-xs">
            <span className="text-zinc-700 dark:text-zinc-200">Desligar do stock?</span>
            <button type="button" className="rounded bg-rose-600 px-2 py-1 font-semibold text-white"
              onClick={(e) => { e.stopPropagation(); setConfirmar(false); onDesligar(); }}>Sim</button>
            <button type="button" className="rounded px-2 py-1 font-semibold text-zinc-600 dark:text-zinc-300"
              onClick={(e) => { e.stopPropagation(); setConfirmar(false); }}>Não</button>
          </span>
        )}
      </div>
    );
  }
  const termo = q.trim().toLowerCase();
  const lista = termo.length < 2 ? [] : artigos
    .filter((a) => `${a.numero} ${a.nome} ${a.nomeFatura ?? ''} ${a.sku}`.toLowerCase().includes(termo))
    .slice(0, 8);
  return (
    <div>
      <input className={input} value={q} onChange={(e) => setQ(e.target.value)} placeholder="Procura o artigo (nome, nº ou SKU)…" aria-label="Procurar artigo do stock" />
      {lista.length > 0 && (
        <ul className="mt-1 divide-y divide-zinc-100 rounded-lg border border-zinc-200 bg-white text-sm dark:divide-zinc-800 dark:border-zinc-700 dark:bg-zinc-950">
          {lista.map((a) => (
            <li key={a.id}>
              <button type="button" className="flex w-full items-center gap-2 px-3 py-2 text-left hover:bg-zinc-50 dark:hover:bg-zinc-900" onClick={() => { onEscolher(a); setQ(''); }}>
                <span className="text-xs text-zinc-500">nº {a.numero}</span>
                <span className="flex-1 truncate">{a.nomeFatura ?? a.nome}</span>
                <span className="tabular-nums text-zinc-600 dark:text-zinc-400">{a.stock} un · {a.precoEfetivoCents != null ? euro(a.precoEfetivoCents / 100) : 'sem preço'}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {termo.length >= 2 && lista.length === 0 && <p className="mt-1 text-xs text-zinc-500">Nenhum artigo com «{q}».</p>}
    </div>
  );
}

/**
 * Sprint 614 (Doc 97): criar/editar um produto da loja. As regras legais (garantia mínima, regime da
 * margem) estão no servidor; aqui só se ajuda a escolher bem e se mostra o lucro real.
 */
export default function ProdutoLojaEditor() {
  const { id } = useParams();
  const novo = !id || id === 'novo';
  const navigate = useNavigate();
  const qc = useQueryClient();
  const confirm = useConfirm();
  const produto = useQuery({ queryKey: ['loja', 'produto', id], queryFn: () => lojaApi.get(id!), enabled: !novo });
  const [f, setF] = useState<GuardarProdutoLoja>(VAZIO);
  const [carregado, setCarregado] = useState(novo);
  const [seo, setSeo] = useState(false);
  const [envio, setEnvio] = useState<number | null>(null);
  const [params] = useSearchParams();
  const artigos = useQuery({ queryKey: ['artigos', 'lista-loja'], queryFn: () => artigosApi.list() });
  const ligado = !!f.artigoId;

  // «Pôr na loja» a partir de um artigo: /loja/novo?artigo=<id>
  const artigoInicial = params.get('artigo');
  const [prefill, setPrefill] = useState(false);
  useEffect(() => {
    if (!novo || prefill || !artigoInicial || !artigos.data) return;
    const a = artigos.data.find((x) => x.id === artigoInicial);
    if (a) setF((s) => ({ ...doArtigo(s, a), estado: LojaEstado.Novo, categoria: categoriaDoArtigo(a.categoria, LojaCategoria.Acessorios) }));
    setPrefill(true);
  }, [novo, prefill, artigoInicial, artigos.data]);
  const fileRef = useRef<HTMLInputElement>(null);

  // Sprint 672: um produto que já existe grava sozinho (sem botão «Guardar»). Um novo cria-se com «Criar produto».
  const auto = useAutosave(f, async (v) => {
    const r = await lojaApi.update(id!, v);
    qc.setQueryData(['loja', 'produto', r.id], r);
    void qc.invalidateQueries({ queryKey: ['loja', 'produtos'] });
  }, { ativo: !novo && carregado && !!f.titulo.trim() });

  useEffect(() => {
    if (produto.data && !carregado) {
      const inicial = paraForm(produto.data);
      setF(inicial);
      auto.reiniciar(inicial);
      setCarregado(true);
    }
  }, [produto.data, carregado, auto]);

  const set = <K extends keyof GuardarProdutoLoja>(k: K, v: GuardarProdutoLoja[K]) => setF((s) => ({ ...s, [k]: v }));

  // Sprint 672: a IA escreve descrição, especificações e textos do Google a partir do que já está no formulário.
  const gerar = useMutation({
    mutationFn: () => lojaApi.gerarTexto(f),
    onSuccess: (t) => {
      setF((s) => ({
        ...s,
        descricao: t.descricao,
        specs: t.specs.length ? t.specs : s.specs,
        seoTitulo: s.seoTitulo || t.seoTitulo || null,
        seoDescricao: s.seoDescricao || t.seoDescricao || null,
      }));
      if (t.seoTitulo || t.seoDescricao) setSeo(true);
      toast.success('Texto gerado', 'Revê e ajusta o que quiseres.');
    },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  const refrescar = (p: ProdutoLoja) => {
    // 24/11: a chave é o id da rota (pode vir em maiúsculas num link colado) — com p.id o ecrã não mudava após fotos.
    qc.setQueryData(['loja', 'produto', novo ? p.id : id], p);
    qc.invalidateQueries({ queryKey: ['loja', 'produtos'] });
  };

  const guardar = useMutation({
    mutationFn: () => (novo ? lojaApi.create(f) : lojaApi.update(id!, f)),
    onSuccess: (p) => {
      refrescar(p);
      toast.success(novo ? `Produto #${p.numero} criado — agora põe as fotos.` : 'Guardado.');
      if (novo) navigate(`/loja/${p.id}`, { replace: true });
      else setF(paraForm(p));
    },
    onError: (e) => toast.error(apiErrorMessage(e) || 'Não foi possível guardar.'),
  });

  const publicar = useMutation({
    mutationFn: async (sim: boolean) => { await auto.gravarJa(); return lojaApi.publicar(id!, sim); },
    onSuccess: (p) => {
      refrescar(p);
      toast.success(p.publicado ? 'Publicado — aparece no site dentro de 1 a 2 minutos.' : 'Sai do site dentro de 1 a 2 minutos.');
    },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });

  const fotoMut = useMutation({
    mutationFn: async (files: File[]) => {
      let ultimo: ProdutoLoja | null = null;
      for (const [i, file] of files.entries()) {
        ultimo = await lojaApi.enviarFoto(id!, file, null, (x) => setEnvio((i + x) / files.length));
      }
      return ultimo;
    },
    onSuccess: (p) => p && refrescar(p),
    onError: (e) => toast.error(e instanceof Error ? e.message : apiErrorMessage(e)),
    onSettled: () => setEnvio(null),
  });

  const ordenar = useMutation({
    mutationFn: (ordem: string[]) => lojaApi.ordenarFotos(id!, ordem),
    onSuccess: refrescar,
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  // 23/11: fotos oficiais do fornecedor (pelo código da fatura do artigo ligado) — sem ir ao site delas à mão.
  const fotosFornecedor = useMutation({
    mutationFn: () => lojaApi.fotosFornecedor(id!),
    onSuccess: (r) => {
      refrescar(r.produto);
      if (r.fotosImportadas) toast.success(`${r.fotosImportadas} foto(s) do fornecedor adicionadas`, r.aviso ?? undefined);
      else toast.error(r.aviso ?? 'Não encontrei fotos novas.');
    },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  const apagarFoto = useMutation({
    mutationFn: (fotoId: string) => lojaApi.apagarFoto(id!, fotoId),
    onSuccess: refrescar,
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  const apagar = useMutation({
    mutationFn: () => lojaApi.apagar(id!),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['loja', 'produtos'] });
      toast.success('Produto apagado.');
      navigate('/loja');
    },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });

  if (!novo && (produto.isLoading || !carregado)) return <SkeletonCard />;
  if (!novo && produto.isError) return <p className="text-sm text-rose-600">{apiErrorMessage(produto.error)}</p>;

  const p = produto.data;
  const { iva, lucro } = estimar(f);
  // 30/11: peças pulled são usadas — 18 meses, como os bens usados.
  const qualidadeVista = f.qualidade === 'nenhuma' ? null : f.qualidade ?? p?.qualidadeEfetiva ?? null;
  const minimoGarantia = f.estado === LojaEstado.Usado || qualidadeVista === 'pulled' ? 18 : 36;
  const fotos = p?.fotos ?? [];

  const mudarEstado = (estado: LojaEstado) =>
    setF((s) => ({
      ...s,
      estado,
      grau: segundaMao(estado) ? s.grau : null,
      bateriaSaudePct: segundaMao(estado) ? s.bateriaSaudePct : null,
      bateriaNova: segundaMao(estado) ? s.bateriaNova : false,
      regimeIva: segundaMao(estado) ? s.regimeIva : LojaRegimeIva.Normal,
      garantiaMeses: Math.max(s.garantiaMeses, estado === LojaEstado.Usado ? 18 : 36),
    }));

  const mover = (fotoId: string, delta: number) => {
    const ids = fotos.map((x) => x.id);
    const i = ids.indexOf(fotoId);
    const j = i + delta;
    if (j < 0 || j >= ids.length) return;
    [ids[i], ids[j]] = [ids[j], ids[i]];
    ordenar.mutate(ids);
  };

  return (
    <div className="mx-auto max-w-4xl space-y-4 pb-24">
      <Link to="/loja" className="inline-flex min-h-10 items-center gap-1 text-sm text-zinc-600 dark:text-zinc-300">
        <ArrowLeft size={16} /> Loja online
      </Link>

      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight">{novo ? 'Novo produto' : `#${p?.numero} · ${p?.titulo}`}</h1>
          {p && (
            <p className="mt-1 text-sm text-zinc-500">
              {p.publicado ? 'No site' : 'Rascunho — ainda não aparece no site'}
              {p.publicado && (
                <a href={p.urlSite} target="_blank" rel="noreferrer" className="ml-2 inline-flex items-center gap-1 text-brand-700 hover:underline dark:text-brand-300">
                  ver página <ExternalLink size={13} />
                </a>
              )}
            </p>
          )}
        </div>
        {p && (
          <Button
            variant={p.publicado ? 'secondary' : 'primary'}
            leftIcon={<Globe size={16} />}
            loading={publicar.isPending}
            onClick={() => publicar.mutate(!p.publicado)}
          >
            {p.publicado ? 'Tirar do site' : 'Publicar no site'}
          </Button>
        )}
      </div>

      <SectionCard title="Produto">
        <div className="grid gap-3 sm:grid-cols-2">
          <div className="sm:col-span-2">
            <Campo label="Título (como aparece no site e no Google)">
              <input className={input} value={f.titulo} onChange={(e) => set('titulo', e.target.value)} placeholder="Ex.: iPhone 12 Pro Max 256GB Azul Pacífico" />
            </Campo>
          </div>
          <Campo label="Marca"><input className={input} value={f.marca} onChange={(e) => set('marca', e.target.value)} placeholder="Apple, Lenovo, Samsung…" /></Campo>
          <Campo label="Modelo"><input className={input} value={f.modelo ?? ''} onChange={(e) => set('modelo', e.target.value || null)} placeholder="Ex.: IdeaPad Flex 5 14ARE05" /></Campo>
          <Campo label="Categoria">
            <select className={input} value={f.categoria} onChange={(e) => set('categoria', Number(e.target.value) as LojaCategoria)}>
              {Object.entries(CATEGORIA_LABEL).map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </select>
          </Campo>
          <Campo label="Cor"><input className={input} value={f.cor ?? ''} onChange={(e) => set('cor', e.target.value || null)} /></Campo>
          <Campo label="Memória RAM (GB)"><input className={input} inputMode="numeric" value={f.ramGb ?? ''} onChange={(e) => set('ramGb', numOuNull(e.target.value))} /></Campo>
          <Campo label="Armazenamento (GB)"><input className={input} inputMode="numeric" value={f.armazenamentoGb ?? ''} onChange={(e) => set('armazenamentoGb', numOuNull(e.target.value))} /></Campo>
        </div>
      </SectionCard>

      <SectionCard title="Estado e garantia">
        <div className="grid gap-3 sm:grid-cols-2">
          <Campo label="Estado">
            <select className={input} value={f.estado} onChange={(e) => mudarEstado(Number(e.target.value) as LojaEstado)}>
              {Object.entries(ESTADO_LABEL).map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </select>
          </Campo>
          {segundaMao(f.estado) && (
            <Campo label="Grau estético">
              <select className={input} value={f.grau ?? ''} onChange={(e) => set('grau', e.target.value === '' ? null : (Number(e.target.value) as LojaGrau))}>
                <option value="">—</option>
                {Object.entries(GRAU_LABEL).map(([v, l]) => <option key={v} value={v}>{l}</option>)}
              </select>
            </Campo>
          )}
          {segundaMao(f.estado) && (
            <Campo label="Saúde da bateria (%)" hint="A «capacidade máxima» que o equipamento mostra. Aparece no cartão e na página do produto.">
              <div className="flex items-center gap-3">
                <input className={input} inputMode="numeric" value={f.bateriaSaudePct ?? ''} placeholder="ex.: 100"
                  onChange={(e) => set('bateriaSaudePct', numOuNull(e.target.value))} />
                <label className="flex shrink-0 items-center gap-1.5 text-sm">
                  <input type="checkbox" checked={f.bateriaNova ?? false} onChange={(e) => set('bateriaNova', e.target.checked)} />
                  Bateria nova
                </label>
              </div>
            </Campo>
          )}
          <Campo label="Oferta" hint="O que vai de oferta com o produto (ex.: «Capa preta»). Aparece como etiqueta no site.">
            <input className={input} value={f.oferta ?? ''} maxLength={80} placeholder="ex.: Capa preta" onChange={(e) => set('oferta', e.target.value || null)} />
          </Campo>
          <Campo label="Garantia ao cliente (meses)" hint={`Mínimo legal: ${minimoGarantia} meses${f.estado === LojaEstado.Usado ? ' (com acordo expresso)' : ' — novos (mesmo de caixa aberta) e recondicionados'}.`}>
            <input className={input} inputMode="numeric" value={f.garantiaMeses} onChange={(e) => set('garantiaMeses', Number(e.target.value) || 0)} />
          </Campo>
          <Campo label="Classificação da peça" hint={f.qualidade == null
            ? (p?.qualidadeEfetiva ? `Automática: «${QUALIDADES_PECA.find((q) => q.chave === p.qualidadeEfetiva)?.rotulo}» (do nome na fatura).` : 'Automática: a fatura não diz a qualidade — escolhe-a para aparecer a etiqueta no site.')
            : 'Aparece como etiqueta no site (cartão e página do produto).'}>
            <select className={input} value={f.qualidade ?? ''} onChange={(e) => {
              const q = e.target.value || null;
              setF((s) => ({ ...s, qualidade: q,
                // Pulled = usada: propõe 18 meses; ao sair de pulled volta aos 36 se estava nos 18.
                garantiaMeses: q === 'pulled' && s.garantiaMeses === 36 ? 18 : q !== 'pulled' && s.garantiaMeses === 18 && s.estado !== LojaEstado.Usado ? 36 : s.garantiaMeses }));
            }}>
              <option value="">Automática (o que diz a fatura)</option>
              {QUALIDADES_PECA.map((q) => <option key={q.chave} value={q.chave}>{q.rotulo} — {q.ajuda}</option>)}
              <option value="nenhuma">Sem etiqueta (acessórios)</option>
            </select>
          </Campo>
          <Campo label="Regime de IVA" hint="Margem: só bens em segunda mão comprados sem IVA (ex.: a particulares). O cliente vê sempre o mesmo preço.">
            <select className={input} value={f.regimeIva} disabled={!segundaMao(f.estado)} onChange={(e) => set('regimeIva', Number(e.target.value) as LojaRegimeIva)}>
              <option value={LojaRegimeIva.Normal}>Normal (23 % sobre o preço)</option>
              <option value={LojaRegimeIva.Margem}>Margem (IVA só sobre o lucro)</option>
            </select>
          </Campo>
        </div>
      </SectionCard>

      <SectionCard title="Origem, preço e lucro">
        <div className="mb-3">
          <Campo label="Artigo do stock" hint={ligado
            ? 'O preço, o custo e as unidades vêm do artigo. Muda-os no artigo; quando vendes ao balcão, a loja atualiza sozinha.'
            : 'Liga a um artigo para o preço e o stock serem sempre os do balcão.'}>
            <ArtigoDoStock artigoId={f.artigoId} artigos={artigos.data ?? []}
              onEscolher={(a) => setF((s) => ({ ...doArtigo(s, a), categoria: categoriaDoArtigo(a.categoria, s.categoria) }))}
              onDesligar={() => set('artigoId', null)} />
          </Campo>
        </div>
        <div className="grid gap-3 sm:grid-cols-2">
          <Campo label="De onde vem">
            <select className={input} disabled={ligado} value={f.origem} onChange={(e) => {
              const origem = Number(e.target.value) as LojaOrigem;
              setF((s) => ({ ...s, origem, disponibilidade: null }));
            }}>
              <option value={LojaOrigem.Proprio}>Meu (está na loja)</option>
              <option value={LojaOrigem.Fornecedor}>Do fornecedor (por encomenda)</option>
            </select>
          </Campo>
          <Campo label="Disponibilidade">
            <select className={input} disabled={ligado} value={f.disponibilidade ?? ''} onChange={(e) => set('disponibilidade', e.target.value === '' ? null : (Number(e.target.value) as LojaDisponibilidade))}>
              <option value="">Automática ({f.origem === LojaOrigem.Fornecedor ? 'por encomenda' : 'em stock'})</option>
              {Object.entries(DISPONIBILIDADE_LABEL).map(([v, l]) => <option key={v} value={v}>{l}</option>)}
            </select>
          </Campo>
          <Campo label="Preço de venda (€, final ao cliente)" hint={ligado ? (f.precoProprio ? 'Preço só da loja (o balcão continua com o do artigo).' : 'Vem do artigo (o mesmo do balcão).') : undefined}>
            <CampoEuros disabled={ligado && !f.precoProprio} value={f.preco || null} onChange={(v) => set('preco', v ?? 0)} />
            {ligado && (
              <label className="mt-1.5 flex items-center gap-2 text-xs text-zinc-600 dark:text-zinc-300">
                <input type="checkbox" checked={!!f.precoProprio} onChange={(e) => set('precoProprio', e.target.checked)} />
                Preço diferente na loja (ex.: película enviada sem aplicação)
              </label>
            )}
          </Campo>
          <Campo label="Custo (€) — só tu vês" hint={f.regimeIva === LojaRegimeIva.Margem ? 'Preço a que compraste o equipamento (sem as peças da reparação).' : undefined}>
            <CampoEuros disabled={ligado} value={f.custo ?? null} onChange={(v) => set('custo', v)} />
          </Campo>
          <Campo label="Preço antes (€) — promoção" hint="Aparece riscado na loja. Por lei tem de ser o preço mais baixo que praticaste nos últimos 30 dias.">
            <CampoEuros value={f.precoAnterior ?? null} onChange={(v) => set('precoAnterior', v)} />
          </Campo>
          <Campo label="Unidades em stock" hint="Com 1 ou 2 aparece «Últimas unidades». Vazio = não mostra.">
            <input className={input} inputMode="numeric" disabled={ligado} value={f.unidades ?? ''} onChange={(e) => { const v = numOuNull(e.target.value); set('unidades', v == null ? null : Math.max(0, Math.round(v))); }} />
          </Campo>
        </div>
        <dl className="mt-3 grid grid-cols-3 gap-2 rounded-lg bg-zinc-50 p-3 text-sm dark:bg-zinc-950">
          <div><dt className="text-xs text-zinc-500">Cliente paga</dt><dd className="font-semibold tabular-nums">{euro(f.preco)}</dd></div>
          <div><dt className="text-xs text-zinc-500">IVA ao Estado</dt><dd className="font-semibold tabular-nums">{euro(iva)}</dd></div>
          <div><dt className="text-xs text-zinc-500">Lucro real</dt><dd className={`font-semibold tabular-nums ${lucro != null && lucro < 0 ? 'text-rose-600' : 'text-emerald-700 dark:text-emerald-300'}`}>{lucro == null ? 'põe o custo' : euro(lucro)}</dd></div>
        </dl>
      </SectionCard>

      <SectionCard title="Descrição e especificações"
        action={
          <Button variant="secondary" size="sm" disabled={gerar.isPending || !f.titulo.trim()} onClick={() => gerar.mutate()}
            leftIcon={gerar.isPending ? <Loader2 size={14} className="animate-spin" /> : <Sparkles size={14} />}
            title={f.titulo.trim() ? 'A IA escreve a descrição, as especificações e os textos do Google com os dados acima' : 'Escreve primeiro o título'}>
            {gerar.isPending ? 'A escrever… (até 1 min)' : f.descricao ? 'Reescrever com IA' : 'Gerar com IA'}
          </Button>
        }>
        <Campo label="Descrição">
          <textarea className={`${input} min-h-28 py-2`} value={f.descricao ?? ''} onChange={(e) => set('descricao', e.target.value || null)}
            placeholder="O que é, para quem é, estado real (riscos, bateria…), o que inclui." />
        </Campo>
        <p className="mb-2 mt-4 text-sm font-medium text-zinc-700 dark:text-zinc-300">Tabela de especificações</p>
        <div className="space-y-2">
          {f.specs.map((s, i) => (
            <div key={i} className="flex gap-2">
              <input className={input} value={s.nome} placeholder="Ex.: Processador" onChange={(e) => set('specs', f.specs.map((x, j) => (j === i ? { ...x, nome: e.target.value } : x)))} />
              <input className={input} value={s.valor} placeholder="Ex.: AMD Ryzen 3 4300U" onChange={(e) => set('specs', f.specs.map((x, j) => (j === i ? { ...x, valor: e.target.value } : x)))} />
              <button type="button" aria-label="Remover linha" className="grid min-h-11 w-11 shrink-0 place-items-center rounded-lg text-zinc-400 hover:bg-zinc-100 dark:hover:bg-zinc-800" onClick={() => set('specs', f.specs.filter((_, j) => j !== i))}>
                <X size={16} />
              </button>
            </div>
          ))}
          <Button variant="ghost" size="sm" leftIcon={<Plus size={14} />} onClick={() => set('specs', [...f.specs, { nome: '', valor: '' }])}>Adicionar linha</Button>
        </div>
      </SectionCard>

      <SectionCard title="Google (opcional)">
        {!seo ? (
          <button type="button" className="text-sm font-medium text-brand-700 dark:text-brand-300" onClick={() => setSeo(true)}>
            Personalizar endereço, título e descrição para o Google
          </button>
        ) : (
          <div className="grid gap-3">
            <Campo label="Endereço" hint={p?.publicado ? 'Depois de publicado o endereço não muda (o Google já o conhece).' : 'Vazio = gerado a partir do título.'}>
              <input className={input} value={f.slug ?? ''} disabled={p?.publicado} onChange={(e) => set('slug', e.target.value || null)} />
            </Campo>
            <Campo label={`Título no Google (${(f.seoTitulo ?? '').length}/70)`}><input className={input} maxLength={70} value={f.seoTitulo ?? ''} onChange={(e) => set('seoTitulo', e.target.value || null)} /></Campo>
            <Campo label={`Descrição no Google (${(f.seoDescricao ?? '').length}/170)`}><textarea className={`${input} min-h-20 py-2`} maxLength={170} value={f.seoDescricao ?? ''} onChange={(e) => set('seoDescricao', e.target.value || null)} /></Campo>
          </div>
        )}
      </SectionCard>

      {p && (
        <SectionCard title={`Fotos (${fotos.length})`} action={(
          <Button variant="secondary" size="sm" disabled={fotosFornecedor.isPending || fotos.length >= 8} onClick={() => fotosFornecedor.mutate()}
            leftIcon={fotosFornecedor.isPending ? <Loader2 size={14} className="animate-spin" /> : <Download size={14} />}
            title={ligado ? 'Vai buscar as fotos oficiais ao site do fornecedor pelo código da fatura' : 'Liga primeiro o produto a um artigo do stock'}>
            {fotosFornecedor.isPending ? 'A buscar…' : 'Fotos do fornecedor'}
          </Button>
        )}>
          <p className="mb-3 text-sm text-zinc-500">A 1.ª é a principal. Nos teus recondicionados usa fotos reais (frente, trás, lados e riscos).</p>
          <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            {fotos.map((x, i) => (
              <figure key={x.id} className="overflow-hidden rounded-lg border border-zinc-200 dark:border-zinc-800">
                <div className="grid aspect-square place-items-center bg-zinc-50 dark:bg-zinc-950">
                  {x.url ? <img src={x.url} alt={x.alt ?? ''} className="h-full w-full object-contain" /> : <span className="text-xs text-zinc-400">a enviar…</span>}
                </div>
                <figcaption className="flex items-center justify-between gap-1 p-1">
                  <button type="button" disabled={i === 0} aria-label="Para a esquerda" className="grid min-h-9 w-9 place-items-center rounded-md hover:bg-zinc-100 disabled:opacity-30 dark:hover:bg-zinc-800" onClick={() => mover(x.id, -1)}>
                    <ArrowLeft size={14} />
                  </button>
                  <span className="text-xs text-zinc-500">{i === 0 ? 'Principal' : i + 1}</span>
                  <button type="button" aria-label="Apagar foto" className="grid min-h-9 w-9 place-items-center rounded-md text-rose-600 hover:bg-rose-50 dark:hover:bg-rose-950/40" onClick={() => apagarFoto.mutate(x.id)}>
                    <Trash2 size={14} />
                  </button>
                </figcaption>
              </figure>
            ))}
            <button type="button" onClick={() => fileRef.current?.click()} disabled={fotoMut.isPending}
              className="grid aspect-square place-items-center rounded-lg border-2 border-dashed border-zinc-300 text-sm text-zinc-500 hover:border-brand-400 hover:text-brand-700 dark:border-zinc-700">
              <span className="flex flex-col items-center gap-1">
                <ImagePlus size={22} />
                {envio != null ? `${Math.round(envio * 100)} %` : 'Adicionar fotos'}
              </span>
            </button>
          </div>
          <input ref={fileRef} type="file" accept="image/jpeg,image/png,image/webp" multiple hidden
            onChange={(e) => { const fs = Array.from(e.target.files ?? []); e.target.value = ''; if (fs.length) fotoMut.mutate(fs); }} />
        </SectionCard>
      )}

      <div className="fixed inset-x-0 bottom-0 z-30 border-t border-zinc-200 bg-white/95 p-3 backdrop-blur dark:border-zinc-800 dark:bg-zinc-900/95 lg:pl-64">
        <div className="mx-auto flex max-w-4xl items-center justify-between gap-2">
          {p && !p.publicado ? (
            <Button variant="dangerSoft" leftIcon={<Trash2 size={15} />} onClick={async () => {
              if (await confirm({ title: `Apagar #${p.numero}?`, description: 'Apaga o produto e as fotos. Não volta atrás.', confirmLabel: 'Apagar', destructive: true })) apagar.mutate();
            }}>Apagar</Button>
          ) : <span />}
          {novo ? (
            <Button size="lg" leftIcon={<Save size={16} />} loading={guardar.isPending} onClick={() => guardar.mutate()}>Criar produto</Button>
          ) : (
            <AutosaveStatus estado={f.titulo.trim() ? auto.estado : 'erro'} erro={f.titulo.trim() ? auto.erro : 'Falta o título — não guardei'} onTentar={f.titulo.trim() ? auto.tentarDeNovo : undefined} />
          )}
        </div>
      </div>
    </div>
  );
}
