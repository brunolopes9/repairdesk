import type { RegimeIva } from '../fornecedores/api';

/** Linha de compra = lote de stock. Valores em euros (decimais), calculados pelo motor de IVA do backend. */
export interface CompraLinhaVenda {
  vendaId: string;
  numero: number;
  data: string;
  quantidade: number;
  totalComIva: number;
  lucro: number;
  fatura: string | null;
  entregue: boolean;
}

export interface CompraLinha {
  id: string;
  /** Nº do lote (sequencial por empresa, como o nº de linha do Excel). */
  numero: number;
  descricao: string;
  quantidade: number;
  quantidadeVendida: number;
  quantidadeAbatida: number;
  quantidadeEmStock: number;
  precoUnitarioPago: number;
  taxaIvaCompra: number;
  lucroUnitario: number;
  localizacao: string | null;
  custoSemIva: number;
  ivaPagoNaCompra: number;
  autoliquidacaoUe: number;
  lucroComIva: number;
  precoVendaSemIva: number;
  ivaDaVenda: number;
  precoFinalComIva: number;
  ivaAPagarEstado: number;
  totalPago: number;
  totalSemIva: number;
  /** Sprint 581: código do produto no fornecedor; artigo da loja a que o lote pertence; peça de reparação (sem artigo). */
  skuFornecedor: string | null;
  artigoId: string | null;
  artigoNome: string | null;
  pecaReparacao: boolean;
  /** 18/11: portes da compra que cabem a uma unidade (repartidos pelo valor). */
  portesUnidade?: number;
  /** Sprint 589: vendas que tiraram unidades deste lote, com o lucro real (depois da peça e do IVA). */
  vendas?: CompraLinhaVenda[] | null;
  /** 15/12: IMEI do equipamento (regime da margem). */
  imei?: string | null;
  /** 17/12: peças gastas a preparar o equipamento (por unidade, sem IVA) — só no lucro. */
  custoPreparacao?: number | null;
}

export interface CompraDocumento {
  id: string;
  /** Nº da compra (sequencial por empresa). */
  numero: number;
  fornecedorId: string;
  fornecedorNome: string;
  regimeIva: RegimeIva;
  data: string;
  numeroFatura: string | null;
  numerosEncomenda: string[];
  metodoPagamento: string | null;
  portesPagos: number;
  portesIva: number | null;
  totalDocumento: number | null;
  notas: string | null;
  faturaEmFalta: boolean;
  supplierInvoiceImportId: string | null;
  unidades: number;
  unidadesEmStock: number;
  totalLinhasPago: number;
  totalCalculado: number;
  diferenca: number | null;
  temDiferenca: boolean;
  linhas: CompraLinha[];
  /** 30/11: stock anterior ao início de atividade (sem fatura, sem IVA de entrada, fora do apuramento). */
  stockInicial?: boolean;
  /** 15/12: compra a particular de bens em segunda mão — regime da margem (DL 199/96). */
  regimeMargem?: boolean;
}

export interface CompraLinhaWrite {
  id: string | null;
  descricao: string;
  quantidade: number;
  precoUnitarioPago: number;
  /** null → taxa do regime do fornecedor (23% nacional, 0% UE). */
  taxaIvaCompra: number | null;
  /** null → 1 € películas/vidros, 5 € resto. */
  lucroUnitario: number | null;
  localizacao: string | null;
  /** Sprint 581: SKU do fornecedor (liga sozinho ao artigo já conhecido). */
  skuFornecedor?: string | null;
  /** 15/12: IMEI (obrigatório em regime da margem). */
  imei?: string | null;
  /** 17/12: peças gastas a preparar o equipamento (por unidade, sem IVA) — só no lucro. */
  custoPreparacao?: number | null;
}

export interface CompraDocumentoWrite {
  fornecedorId: string;
  data: string;
  numeroFatura: string | null;
  numerosEncomenda: string[] | null;
  metodoPagamento: string | null;
  portesPagos: number;
  portesIva: number | null;
  totalDocumento: number | null;
  notas: string | null;
  linhas: CompraLinhaWrite[];
  ignorarDuplicado?: boolean;
  /** Sprint 574: corrigir dados de uma fatura já registada (só Admin). */
  corrigirDadosDaFatura?: boolean;
  /** 30/11: stock anterior ao início de atividade. */
  stockInicial?: boolean;
  /** 15/12: compra a particular — regime da margem. */
  regimeMargem?: boolean;
}

export interface CompraFiltro {
  q?: string;
  fornecedorId?: string;
  faturaEmFalta?: boolean;
  de?: string;
  ate?: string;
  page?: number;
  pageSize?: number;
  sort?: string;
  dir?: 'asc' | 'desc';
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export interface InventarioLinha {
  linhaId: string;
  /** Nº do lote. */
  numero: number;
  documentoId: string;
  fornecedor: string;
  data: string;
  referencia: string;
  faturaEmFalta: boolean;
  descricao: string;
  localizacao: string | null;
  quantidadeEmStock: number;
  precoUnitarioPago: number;
  totalPago: number;
  totalSemIva: number;
  precoFinalComIva: number;
  /** Totais do que está em stock (quantidade × por unidade). */
  lucro: number;
  ivaAPagarEstado: number;
  taxaIvaCompra: number;
  /** Sprint 566: artigo da loja a que o lote pertence. */
  artigoId: string | null;
  artigoSku: string | null;
  /** Sprint 570: preço de venda do artigo (próprio ou da categoria) — o editor de vendas propõe este. */
  precoVendaArtigo: number | null;
  /** Sprint 585: texto proposto para a fatura ao cliente, em português ("Ecrã iPhone 14 Pro Max"). */
  textoVenda?: string | null;
  /** Sprint 671: lucro por unidade (s/ IVA) gravado no lote; IVA da compra autoliquidado (UE); nome do artigo. */
  lucroUnitario: number;
  autoliquidacaoUe: boolean;
  artigoNome?: string | null;
  /** 18/11: portes da compra que cabem a uma unidade (repartidos pelo valor). */
  portesUnidade?: number;
  /** 15/12: lote em regime da margem (usado comprado a particular). */
  regimeMargem?: boolean;
}

export interface ResumoColuna {
  unidades: number;
  valorCobradoComIva: number;
  valorPecasPago: number;
  ivaDaVenda: number;
  ivaJaPagoFornecedores: number;
  ivaAPagarEstado: number;
  ivaAPagarNacionais: number;
  ivaAPagarUe: number;
  lucro: number;
}

export interface ResumoFornecedor {
  fornecedorId: string;
  nome: string;
  regimeIva: RegimeIva;
  documentos: number;
  totalPecas: number;
  ivaPecas: number;
  portes: number;
  totalGasto: number;
  faturasEmFalta: number;
}

export interface ResumoCompras {
  taxaIvaVenda: number;
  jaVendido: ResumoColuna;
  emStock: ResumoColuna;
  autoliquidacaoUeDeclarada: number;
  ivaComprasNacionais: number;
  ivaPortesNacionais: number;
  portesPagos: number;
  documentosComFaturaEmFalta: number;
  documentosComDiferenca: number;
  porFornecedor: ResumoFornecedor[];
}

export interface SimuladorRequest {
  precoPago: number;
  regime: RegimeIva;
  lucro: number;
  precoVendaComIva: number | null;
}

export interface SimuladorResponse {
  custoSemIva: number;
  ivaPagoNaCompra: number;
  autoliquidacaoUe: number;
  precoVendaSemIva: number;
  ivaDaVenda: number;
  precoFinalComIva: number;
  ivaAPagarEstado: number;
  lucroQueSobra: number;
  vendaIvaAPagar: number | null;
  vendaLucro: number | null;
}

export interface ImportComprasResultado {
  fornecedoresCriados: number;
  fornecedoresAtualizados: number;
  documentosCriados: number;
  documentosJaExistentes: number;
  linhas: number;
  avisos: string[];
}

// ---------- Sprint 560: faturas recebidas ↔ compras ----------

export interface FaturaLinhaLida {
  descricao: string;
  quantidade: number;
  total: number;
  portes: boolean;
}

export interface FaturaLida {
  importId: string;
  fornecedorId: string | null;
  fornecedor: string | null;
  numero: string | null;
  data: string | null;
  total: number | null;
  portes: number;
  linhas: FaturaLinhaLida[];
}

export interface CandidatoCompra {
  compraId: string;
  numero: number;
  referencia: string;
  data: string;
  faturaEmFalta: boolean;
  portesAtuais: number;
  totalDocumentoAtual: number | null;
  totalLinhas: number;
  motivo: 'mesma_fatura' | 'encomenda' | 'data';
  /** Linhas da compra + portes da fatura − total da fatura (0 = bate certo). */
  diferencaComFatura: number;
  bateCerto: boolean;
  jaDocumentada: boolean;
  linhas: { numero: number; descricao: string; quantidade: number; precoUnitarioPago: number; totalPago: number }[];
}

export type SugestaoFatura = 'associar' | 'rever' | 'nova' | 'duplicada' | 'ilegivel';

export interface CorrespondenciaFatura {
  fatura: FaturaLida;
  sugestao: SugestaoFatura;
  compraSugeridaId: string | null;
  candidatos: CandidatoCompra[];
}

export interface AssociacaoAutomatica {
  associadas: number;
  paraRever: number;
  semCompra: number;
  itens: { importId: string; numero: string | null; compraId: string | null; compraNumero: number | null; resultado: 'associada' | 'rever' | 'sem_compra' | 'duplicada'; erro: string | null }[];
}
