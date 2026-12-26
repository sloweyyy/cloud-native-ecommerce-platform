import {
  createContext,
  useContext,
  useLayoutEffect,
  useMemo,
  useSyncExternalStore,
} from 'react';
import type { ReactNode } from 'react';

import { connectAuthSession } from './attachAuth';
import type { AuthSession, AuthSnapshot } from './types';

export interface AuthContextValue extends AuthSnapshot {
  isAuthenticated: boolean;
  login: AuthSession['login'];
  logout: AuthSession['logout'];
}

const guestSnapshot: AuthSnapshot = {
  user: null,
  isLoading: false,
  error: null,
};

async function warnNoHost() {
  console.warn('[auth] Open this app through the host to sign in.');
}

/** Used when a remote app runs on its own, without the host. */
const guestSession: AuthSession = {
  getSnapshot: () => guestSnapshot,
  subscribe: () => () => undefined,
  getAccessToken: async () => null,
  renew: async () => 'signed-out',
  login: warnNoHost,
  loginAfterRejection: warnNoHost,
  logout: warnNoHost,
};

const AuthContext = createContext<AuthContextValue | null>(null);

export interface AuthProviderProps {
  /** The session of the host. Without one, everybody is a guest. */
  session?: AuthSession;
  children: ReactNode;
}

export function AuthProvider({
  session = guestSession,
  children,
}: AuthProviderProps) {
  const snapshot = useSyncExternalStore(session.subscribe, session.getSnapshot);

  // Runs before the children start their requests in useEffect.
  useLayoutEffect(() => connectAuthSession(session), [session]);

  const value = useMemo<AuthContextValue>(
    () => ({
      ...snapshot,
      isAuthenticated: snapshot.user !== null,
      login: session.login,
      logout: session.logout,
    }),
    [snapshot, session]
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider');
  }
  return value;
}
