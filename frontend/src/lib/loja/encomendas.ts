import { api } from '../api';

// Sprint 656: encomendas da loja online (lopestech.pt/loja) — pagas no site (ifthenpay), preparadas e enviadas pelo dono.

export const EncomendaEstado = {
  AguardaPagamento: 0, Paga: 1, EmPreparacao: 2, Enviada: 3, Entregue: 4, Cancelada: 5, Expirada: 6,
} as const;
export type EncomendaEstado = (typeof EncomendaEstado)[keyof typeof EncomendaEstado];

export const ENCOMENDA_ESTADO_LABEL: Record<EncomendaEstado, string> = {
  0: 'A aguardar pagamento', 1: 'Paga — preparar', 2: 'Em preparação', 3: 'Enviada', 4: 'Entregue', 5: 'Cancelada', 6: 'Não pagou',
};

export interface EncomendaLinha {
  produtoLojaId: string;
  artigoId: string | null;
  slug: string;
  titulo: string;
  quantidade: number;
  precoUnitario: number;
}

export interface Encomenda {
  id: string;
  numero: number;
  referencia: string;
  estado: EncomendaEstado;
  criadaEm: string;
  nome: string;
  email: string;
  telefone: string;
  nif: string | null;
  morada: string;
  codigoPostal: string;
  localidade: string;
  notas: string | null;
  transportadora: string;
  subtotal: number;
  portes: number;
  total: number;
  pagaEm: string | null;
  enviadaEm: string | null;
  entregueEm: string | null;
  canceladaEm: string | null;
  numeroSeguimento: string | null;
  vendaId: string | null;
  problema: string | null;
  linhas: EncomendaLinha[];
  /** 14/12: desconto do código (0 = sem desconto). */
  desconto: number;
  codigoDesconto: string | null;
  metodoPagamento: string | null;
  /** 14/12: nº da fatura da venda (null = por emitir) e quando foi enviada ao cliente. */
  faturaNumero: string | null;
  faturaEnviadaEm: string | null;
  /** 15/12: morada de faturação diferente da de entrega (null = a mesma). */
  faturacaoNome?: string | null;
  faturacaoMorada?: string | null;
  faturacaoCodigoPostal?: string | null;
  faturacaoLocalidade?: string | null;
}

/** 22/12: a fatura que «Emitir» vai criar (preços e totais com IVA). */
export interface FaturaPreviaLinha {
  descricao: string;
  quantidade: number;
  precoUnitario: number;
  desconto: number;
  taxa: number;
  motivoIsencao: string | null;
  total: number;
}

export interface FaturaPrevia {
  documento: string;
  clienteNome: string;
  nif: string | null;
  morada: string | null;
  codigoPostal: string | null;
  localidade: string | null;
  linhas: FaturaPreviaLinha[];
  base: number;
  iva: number;
  total: number;
  pagamento: string | null;
  notas: string | null;
  avisos: string[];
}

/** Página de seguimento dos CTT para um nº de objeto. */
export const linkCtt = (codigo: string) =>
  `https://www.ctt.pt/feapl_2/app/open/objectSearch/objectSearch.jspx?objects=${encodeURIComponent(codigo)}`;

export interface CodigoDesconto {
  id: string;
  codigo: string;
  percentagem: boolean;
  /** Euros ou percentagem. */
  valor: number;
  utilizacoesMax: number | null;
  utilizacoes: number;
  validoAte: string | null;
  minimo: number | null;
  ativo: boolean;
  nota: string | null;
  criadoEm: string;
  descricao: string;
  estado: 'Ativo' | 'Usado' | 'Expirado' | 'Desativado';
}

export interface CodigoDescontoWrite {
  codigo: string | null;
  percentagem: boolean;
  valor: number;
  utilizacoesMax: number | null;
  validoAte: string | null;
  minimo: number | null;
  nota: string | null;
}

export const descontosApi = {
  list: () => api.get<CodigoDesconto[]>('/loja/descontos').then((r) => r.data),
  criar: (req: CodigoDescontoWrite) => api.post<CodigoDesconto>('/loja/descontos', req).then((r) => r.data),
  ativar: (id: string, ativo: boolean) => api.put<CodigoDesconto>(`/loja/descontos/${id}/ativo`, { ativo }).then((r) => r.data),
  apagar: (id: string) => api.delete(`/loja/descontos/${id}`),
};

export const encomendasApi = {
  list: () => api.get<Encomenda[]>('/loja/encomendas').then((r) => r.data),
  mudarEstado: (id: string, estado: EncomendaEstado, numeroSeguimento?: string | null) =>
    api.put<Encomenda>(`/loja/encomendas/${id}/estado`, { estado, numeroSeguimento: numeroSeguimento ?? null }).then((r) => r.data),
  previaFatura: (id: string) => api.get<FaturaPrevia>(`/loja/encomendas/${id}/fatura/previa`).then((r) => r.data),
  emitirFatura: (id: string) => api.post<Encomenda>(`/loja/encomendas/${id}/fatura`).then((r) => r.data),
  enviarFatura: (id: string) => api.post<Encomenda>(`/loja/encomendas/${id}/fatura/enviar`).then((r) => r.data),
  emailsTeste: (para: string | null) =>
    api.post<{ para: string; enviados: number }>('/loja/encomendas/emails-teste', { para }).then((r) => r.data),
};
