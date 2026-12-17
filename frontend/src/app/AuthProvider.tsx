import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import { msUntilRefresh } from '@/app/sessionTiming';
import { authApi, type PasswordLoginInput } from '@/services/authApi';
import { refreshSession, setUnauthorizedHandler } from '@/services/http';
import {
  clearSession,
  isAccessExpired,
  isRefreshExpired,
  loadSession,
  saveSession,
  sessionFromSignIn,
  subscribeToSession,
  type Session,
} from '@/services/session';
import type { SignInUser } from '@/types/api';

interface PendingChallenge {
  challengeId: string;
  identifier: string;
  remember: boolean;
}

interface AuthContextValue {
  status: 'loading' | 'ready';
  session: Session | null;
  user: SignInUser | null;
  pending: PendingChallenge | null;
  can: (permission: string) => boolean;
  signIn: (input: PasswordLoginInput, remember: boolean) => Promise<{ needsOtp: boolean }>;
  verifyOtp: (code: string) => Promise<void>;
  cancelChallenge: () => void;
  signOut: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<'loading' | 'ready'>('loading');
  const [session, setSession] = useState<Session | null>(null);
  const [pending, setPending] = useState<PendingChallenge | null>(null);

  useEffect(() => {
    let cancelled = false;

    async function boot() {
      const stored = loadSession();

      if (stored && isAccessExpired(stored)) {
        if (isRefreshExpired(stored)) {
          clearSession();
        } else {
          try {
            await refreshSession();
          } catch {
            clearSession();
          }
        }
      }

      if (cancelled) return;
      setSession(loadSession());
      setStatus('ready');
    }

    void boot();

    setUnauthorizedHandler(() => setSession(null));
    const unsubscribe = subscribeToSession(() => setSession(loadSession()));

    return () => {
      cancelled = true;
      setUnauthorizedHandler(null);
      unsubscribe();
    };
  }, []);

  // FR-14: rotate the access token before `expiresAt` so an open screen never 401s mid-task. The
  // timer re-arms from the new expiry after each rotation; a failed refresh ends the local session
  // (the host has already rejected the refresh token — there is nothing left to keep).
  const expiresAt = session?.expiresAt;

  useEffect(() => {
    if (!expiresAt) return;

    const delay = msUntilRefresh(expiresAt, Date.now());
    if (delay === null) return;

    let cancelled = false;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const next = await refreshSession();
          if (!cancelled) setSession(next);
        } catch {
          if (cancelled) return;
          clearSession();
          setSession(null);
        }
      })();
    }, delay);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [expiresAt]);

  const signIn = useCallback(async (input: PasswordLoginInput, remember: boolean) => {
    const { data } = await authApi.login(input);

    // A challenge only exists on a host that echoes it (isDev: 1 + AllowDevOtpResponse).
    if (data.otp?.challengeId) {
      setPending({ challengeId: data.otp.challengeId, identifier: input.identifier.trim(), remember });
      return { needsOtp: true };
    }

    const next = sessionFromSignIn(data, remember);
    saveSession(next);
    setSession(next);
    return { needsOtp: false };
  }, []);

  const verifyOtp = useCallback(
    async (code: string) => {
      if (!pending) throw new Error('No pending challenge');
      const { data } = await authApi.verifyOtp(pending.challengeId, code);
      const next = sessionFromSignIn(data, pending.remember);
      saveSession(next);
      setSession(next);
      setPending(null);
    },
    [pending],
  );

  const cancelChallenge = useCallback(() => setPending(null), []);

  const signOut = useCallback(async () => {
    const current = loadSession();
    try {
      if (current?.refreshToken) await authApi.logout(current.refreshToken);
    } catch {
      // Clearing local storage is the part that must always happen.
    }
    clearSession();
    setPending(null);
    setSession(null);
  }, []);

  const can = useCallback(
    (permission: string) =>
      !!session && (session.user.isSuperAdmin || session.user.permissions.includes(permission)),
    [session],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      session,
      user: session?.user ?? null,
      pending,
      can,
      signIn,
      verifyOtp,
      cancelChallenge,
      signOut,
    }),
    [status, session, pending, can, signIn, verifyOtp, cancelChallenge, signOut],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth must be used inside <AuthProvider>');
  return context;
}
