import { api } from '../api';
import { putComProgresso } from '../conteudo/api';

// Sprint 614 (Doc 97): loja do lopestech.pt — produtos geridos no Mender, publicados no site.

export const LojaCategoria = { Smartphones: 0, Computadores: 1, Tablets: 2, Consolas: 3, Acessorios: 4, Outros: 5, Pecas: 6 } as const;
export type LojaCategoria = (typeof LojaCategoria)[keyof typeof LojaCategoria];
export const LojaEstado = { Novo: 0, NovoCaixaAberta: 1, Recondicionado: 2, Usado: 3 } as const;
export type LojaEstado = (typeof LojaEstado)[keyof typeof LojaEstado];
export const LojaGrau = { Premium: 0, Excelente: 1, MuitoBom: 2, Bom: 3 } as const;
export type LojaGrau = (typeof LojaGrau)[keyof typeof LojaGrau];
export const LojaOrigem = { Proprio: 0, Fornecedor: 1 } as const;
export type LojaOrigem = (typeof LojaOrigem)[keyof typeof LojaOrigem];
export const LojaDisponibilidade = { EmStock: 0, PorEncomenda: 1, Esgotado: 2 } as const;
export type LojaDisponibilidade = (typeof LojaDisponibilidade)[keyof typeof LojaDisponibilidade];
export const LojaRegimeIva = { Normal: 0, Margem: 1 } as const;
export type LojaRegimeIva = (typeof LojaRegimeIva)[keyof typeof LojaRegimeIva];

export const CATEGORIA_LABEL: Record<LojaCategoria, string> = {
  0: 'Smartphones', 1: 'Computadores', 2: 'Tablets', 3: 'Consolas', 4: 'Acessórios', 5: 'Outros', 6: 'Peças',
};
export const ESTADO_LABEL: Record<LojaEstado, string> = { 0: 'Novo', 1: 'Novo · caixa aberta', 2: 'Recondicionado', 3: 'Usado' };
export const GRAU_LABEL: Record<LojaGrau, string> = { 0: 'Premium', 1: 'Excelente', 2: 'Muito bom', 3: 'Bom' };
export const DISPONIBILIDADE_LABEL: Record<LojaDisponibilidade, string> = { 0: 'Em stock', 1: 'Por encomenda', 2: 'Esgotado' };

export interface SpecLoja {
  nome: string;
  valor: string;
}

export interface ProdutoLojaFoto {
  id: string;
  ordem: number;
  alt: string | null;
  url: string | null;
  enviada: boolean;
}

export interface ProdutoLoja {
  id: string;
  numero: number;
  slug: string;
  titulo: string;
  marca: string;
  modelo: string | null;
  categoria: LojaCategoria;
  estado: LojaEstado;
  grau: LojaGrau | null;
  garantiaMeses: number;
  regimeIva: LojaRegimeIva;
  origem: LojaOrigem;
  fornecedorId: string | null;
  disponibilidade: LojaDisponibilidade;
  preco: number;
  custo: number | null;
  /** Sprint 654: preço riscado (promoção) e unidades em stock. */
  precoAnterior?: number | null;
  unidades?: number | null;
  ivaEstimado: number;
  lucroEstimado: number | null;
  cor: string | null;
  ramGb: number | null;
  armazenamentoGb: number | null;
  descricao: string | null;
  specs: SpecLoja[];
  seoTitulo: string | null;
  seoDescricao: string | null;
  publicado: boolean;
  publicadoEm: string | null;
  urlSite: string;
  fotos: ProdutoLojaFoto[];
  createdAt: string;
  updatedAt: string | null;
  /** Sprint 655: artigo do stock ligado — preço, custo e unidades vêm dele. */
  artigoId?: string | null;
  artigoNumero?: number | null;
  artigoNome?: string | null;
  precoProprio?: boolean;
  /** 30/11: classificação escolhida (null = automática) e a que o site mostra. */
  qualidade?: string | null;
  qualidadeEfetiva?: string | null;
  /** 10/12: saúde da bateria (%), bateria nova e oferta (ex.: «Capa preta»). */
  bateriaSaudePct?: number | null;
  bateriaNova?: boolean;
  oferta?: string | null;
}

/** 30/11: classificação da peça (etiqueta no site, como na Micro Wire). Igual a QualidadePeca.Todas no servidor. */
export const QUALIDADES_PECA: { chave: string; rotulo: string; ajuda: string }[] = [
  { chave: 'compativel', rotulo: 'Compatível', ajuda: 'nova, fabrico independente, a mais económica' },
  { chave: 'premium', rotulo: 'Premium', ajuda: 'fabrico independente de gama superior' },
  { chave: 'incell', rotulo: 'InCell', ajuda: 'ecrã LCD de fabrico independente' },
  { chave: 'hard-oled', rotulo: 'Hard OLED', ajuda: 'ecrã OLED rígido de fabrico independente' },
  { chave: 'soft-oled', rotulo: 'Soft OLED', ajuda: 'ecrã OLED flexível de fabrico independente' },
  { chave: 'oem', rotulo: 'OEM', ajuda: 'cadeia de fornecimento original, sem marca' },
  { chave: 'sem-placa', rotulo: 'Sem placa', ajuda: 'bateria sem a placa de proteção' },
  { chave: 'recondicionado', rotulo: 'Recondicionado', ajuda: 'componente original com partes substituídas' },
  { chave: 'pulled', rotulo: 'Pulled', ajuda: 'original retirada de outro equipamento (usada — 18 meses)' },
  { chave: 'original', rotulo: 'Original', ajuda: 'peça da marca' },
  { chave: 'service-pack', rotulo: 'Service Pack', ajuda: 'nova e oficial da marca' },
];

export interface GuardarProdutoLoja {
  titulo: string;
  marca: string;
  modelo: string | null;
  categoria: LojaCategoria;
  estado: LojaEstado;
  grau: LojaGrau | null;
  garantiaMeses: number;
  regimeIva: LojaRegimeIva;
  origem: LojaOrigem;
  fornecedorId: string | null;
  disponibilidade: LojaDisponibilidade | null;
  preco: number;
  custo: number | null;
  /** Sprint 654: preço riscado (promoção) e unidades em stock. */
  precoAnterior?: number | null;
  unidades?: number | null;
  cor: string | null;
  ramGb: number | null;
  armazenamentoGb: number | null;
  descricao: string | null;
  specs: SpecLoja[];
  slug: string | null;
  seoTitulo: string | null;
  seoDescricao: string | null;
  /** Sprint 655: artigo do stock (o servidor ignora preço/unidades/custo enviados e usa os do artigo). */
  artigoId?: string | null;
  /** 18/11: com artigo ligado, preço só da loja (ex.: película sem aplicação a 9,90 €). */
  precoProprio?: boolean;
  /** 30/11: classificação da peça; null = automática (o que diz a fatura), «nenhuma» = sem etiqueta. */
  qualidade?: string | null;
  /** 10/12: só recondicionados/usados — saúde da bateria (%) e se foi trocada por nova. */
  bateriaSaudePct?: number | null;
  bateriaNova?: boolean;
  /** 10/12: o que vai de oferta (etiqueta no site). */
  oferta?: string | null;
}

interface UploadFotoTicket {
  fotoId: string;
  uploadUrl: string;
  contentType: string;
  expiraEm: string;
}

const base = '/loja/produtos';

/** Sprint 672: o que a IA propõe (descrição, especificações e textos do Google). */
export interface TextoProdutoGerado {
  descricao: string;
  specs: SpecLoja[];
  seoTitulo: string;
  seoDescricao: string;
}

/** 23/11: o que o «Pôr na loja» automático fez — o ecrã mostra o aviso quando falta algo. */
export interface ProdutoAutomatico {
  produto: ProdutoLoja;
  fotosImportadas: number;
  textoGerado: boolean;
  aviso: string | null;
}

export const lojaApi = {
  /** 23/11: cria o produto do artigo com fotos do fornecedor e texto da IA (rascunho) — até ~2 min. */
  doArtigo: (artigoId: string) =>
    api.post<ProdutoAutomatico>(`${base}/do-artigo/${artigoId}`, null, { timeout: 240_000 }).then((r) => r.data),
  /** 23/11: fotos oficiais do fornecedor para um produto que já existe. */
  fotosFornecedor: (id: string) =>
    api.post<ProdutoAutomatico>(`${base}/${id}/fotos/fornecedor`, null, { timeout: 120_000 }).then((r) => r.data),
  /** Sprint 672: a IA (subscrição do Claude) escreve a partir do formulário — demora até ~1 min. */
  gerarTexto: (b: GuardarProdutoLoja) => api.post<TextoProdutoGerado>(`${base}/gerar-texto`, b, { timeout: 170_000 }).then((r) => r.data),
  list: () => api.get<ProdutoLoja[]>(base).then((r) => r.data),
  get: (id: string) => api.get<ProdutoLoja>(`${base}/${id}`).then((r) => r.data),
  create: (b: GuardarProdutoLoja) => api.post<ProdutoLoja>(base, b).then((r) => r.data),
  update: (id: string, b: GuardarProdutoLoja) => api.put<ProdutoLoja>(`${base}/${id}`, b).then((r) => r.data),
  publicar: (id: string, sim: boolean) =>
    api.post<ProdutoLoja>(`${base}/${id}/${sim ? 'publicar' : 'despublicar'}`).then((r) => r.data),
  apagar: (id: string) => api.delete(`${base}/${id}`),
  ordenarFotos: (id: string, ordem: string[]) => api.put<ProdutoLoja>(`${base}/${id}/fotos/ordem`, ordem).then((r) => r.data),
  apagarFoto: (id: string, fotoId: string) => api.delete<ProdutoLoja>(`${base}/${id}/fotos/${fotoId}`).then((r) => r.data),

  /** Envia a foto direto para o armazenamento (sem passar pelo servidor) e confirma. */
  async enviarFoto(id: string, file: File, alt: string | null, onProgress: (f: number) => void): Promise<ProdutoLoja> {
    const contentType = file.type || 'image/jpeg';
    const t = await api
      .post<UploadFotoTicket>(`${base}/${id}/fotos/upload`, { nomeOriginal: file.name, contentType, bytes: file.size, alt })
      .then((r) => r.data);
    await putComProgresso(t.uploadUrl, file, contentType, onProgress);
    return api.post<ProdutoLoja>(`${base}/${id}/fotos/${t.fotoId}/confirmar`).then((r) => r.data);
  },
};

export const euro = (v: number | null | undefined) =>
  v == null ? '—' : new Intl.NumberFormat('pt-PT', { style: 'currency', currency: 'EUR' }).format(v);
