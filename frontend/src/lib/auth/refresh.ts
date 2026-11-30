import axios from 'axios';
import type { AuthResponse } from './types';

/**
 * 30/11: renovar a sessão aguenta falhas passageiras. Antes, um 502/503 durante um deploy (a API a reiniciar) ou uma
 * falha de rede mandava o Bruno para o login a meio do trabalho. Agora só uma recusa do servidor (400/401/403 —
 * sessão expirada ou revogada) termina a sessão; o resto tenta de novo durante ~1 minuto.
 */
export class FalhaRenovacao extends Error {
  readonly sessaoInvalida: boolean;
  constructor(sessaoInvalida: boolean, cause?: unknown) {
    super(sessaoInvalida ? 'sessao_invalida' : 'servidor_indisponivel', { cause });
    this.sessaoInvalida = sessaoInvalida;
  }
}

const ESPERAS_MS = [1000, 2000, 4000, 8000, 15000, 30000];

const esperar = (ms: number) => new Promise((r) => setTimeout(r, ms));

/** Recusa definitiva do servidor: o cookie de renovação não serve. Tudo o resto (rede, timeout, 5xx, 429) é passageiro. */
export function sessaoRecusada(err: unknown): boolean {
  const status = axios.isAxiosError(err) ? err.response?.status : undefined;
  return status === 400 || status === 401 || status === 403;
}

export async function pedirRenovacao(): Promise<AuthResponse> {
  for (let tentativa = 0; ; tentativa++) {
    try {
      const { data } = await axios.post<AuthResponse>('/api/auth/refresh', null, { withCredentials: true, timeout: 15000 });
      return data;
    } catch (err) {
      if (sessaoRecusada(err)) throw new FalhaRenovacao(true, err);
      if (tentativa >= ESPERAS_MS.length) throw new FalhaRenovacao(false, err);
      await esperar(ESPERAS_MS[tentativa]);
    }
  }
}
