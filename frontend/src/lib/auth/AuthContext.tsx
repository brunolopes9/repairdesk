import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { api } from '../api';
import { clearAccessToken, setAccessToken } from './token';
import { FalhaRenovacao, pedirRenovacao } from './refresh';
import { definirEmpresaDoSeparador, ouvirTrocasDeEmpresa } from './empresaAtiva';
import type { AuthResponse, ChangePasswordRequest, LoginRequest, UpdateMeRequest, UserInfo } from './types';

type Status = 'loading' | 'authenticated' | 'anonymous';

interface AuthState {
  status: Status;
  user: UserInfo | null;
}

interface AuthContextValue extends AuthState {
  login: (req: LoginRequest) => Promise<void>;
  changePassword: (req: ChangePasswordRequest) => Promise<void>;
  updateMe: (req: UpdateMeRequest) => Promise<UserInfo>;
  logout: () => Promise<void>;
  hasRole: (role: string) => boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading', user: null });

  const setAuth = useCallback((data: AuthResponse) => {
    setAccessToken(data.accessToken, data.accessTokenExpiresAt);
    definirEmpresaDoSeparador(data.user.tenantId);
    setState({ status: 'authenticated', user: data.user });
  }, []);

  const setAnon = useCallback(() => {
    clearAccessToken();
    definirEmpresaDoSeparador(null);
    setState({ status: 'anonymous', user: null });
  }, []);

  // Sprint 607: se outro separador trocar de empresa, este recarrega (a sessão é partilhada).
  useEffect(() => ouvirTrocasDeEmpresa(), []);

  const bootstrap = useCallback(async () => {
    // 30/11: ao abrir a app durante um deploy, o servidor responde 502 uns segundos — espera e tenta de novo
    // (até ~3 min) em vez de mostrar o login. Só uma sessão recusada pelo servidor vai para o login.
    for (let ronda = 0; ronda < 3; ronda++) {
      try {
        setAuth(await pedirRenovacao());
        return;
      } catch (err) {
        if (err instanceof FalhaRenovacao && err.sessaoInvalida) break;
      }
    }
    setAnon();
  }, [setAuth, setAnon]);

  useEffect(() => {
    bootstrap();
  }, [bootstrap]);

  useEffect(() => {
    const onUnauthorized = () => setAnon();
    window.addEventListener('auth:unauthorized', onUnauthorized);
    return () => window.removeEventListener('auth:unauthorized', onUnauthorized);
  }, [setAnon]);

  const login = useCallback(
    async (req: LoginRequest) => {
      const { data } = await api.post<AuthResponse>('/auth/login', req);
      setAuth(data);
    },
    [setAuth],
  );

  const changePassword = useCallback(
    async (req: ChangePasswordRequest) => {
      const { data } = await api.post<AuthResponse>('/auth/change-password', req);
      setAuth(data);
    },
    [setAuth],
  );

  // Sprint 420: actualizar perfil próprio (sem reemitir tokens — só refresca user).
  const updateMe = useCallback(async (req: UpdateMeRequest) => {
    const { data } = await api.put<UserInfo>('/auth/me', req);
    setState((s) => ({ ...s, user: data }));
    return data;
  }, []);

  const logout = useCallback(async () => {
    try {
      await api.post('/auth/logout');
    } catch {
      /* ignore */
    } finally {
      setAnon();
    }
  }, [setAnon]);

  const hasRole = useCallback(
    (role: string) => state.user?.roles.includes(role) ?? false,
    [state.user],
  );

  const value = useMemo<AuthContextValue>(
    () => ({ ...state, login, changePassword, updateMe, logout, hasRole }),
    [state, login, changePassword, updateMe, logout, hasRole],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside <AuthProvider>');
  return ctx;
}
