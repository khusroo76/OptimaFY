import type { SignInResult, SignInUser } from '@/types/api';

/**
 * The signed-in session (FR-05). Tokens are storage, not UI: nothing in the app renders or logs
 * `accessToken` / `refreshToken`. "Remember me" keeps the record in localStorage; otherwise it
 * lives in sessionStorage and dies with the tab.
 */
export const SESSION_STORAGE_KEY = 'optimafy.session';

export interface Session {
  accessToken: string;
  tokenType: string;
  expiresAt: string;
  sessionId: string;
  refreshToken: string;
  refreshExpiresAt: string;
  user: SignInUser;
  remember: boolean;
}

function storages(): Storage[] {
  return [window.localStorage, window.sessionStorage];
}

export function sessionFromSignIn(result: SignInResult, remember: boolean): Session {
  return {
    accessToken: result.accessToken,
    tokenType: result.tokenType,
    expiresAt: result.expiresAt,
    sessionId: result.sessionId,
    refreshToken: result.refreshToken,
    refreshExpiresAt: result.refreshExpiresAt,
    user: result.user,
    remember,
  };
}

export function saveSession(session: Session): void {
  clearSession();
  const target = session.remember ? window.localStorage : window.sessionStorage;
  target.setItem(SESSION_STORAGE_KEY, JSON.stringify(session));
}

export function loadSession(): Session | null {
  for (const storage of storages()) {
    const raw = storage.getItem(SESSION_STORAGE_KEY);
    if (!raw) continue;

    try {
      const parsed = JSON.parse(raw) as Partial<Session>;
      if (!parsed.accessToken || !parsed.refreshToken || !parsed.user) {
        storage.removeItem(SESSION_STORAGE_KEY);
        continue;
      }
      return parsed as Session;
    } catch {
      storage.removeItem(SESSION_STORAGE_KEY);
    }
  }

  return null;
}

export function clearSession(): void {
  for (const storage of storages()) {
    storage.removeItem(SESSION_STORAGE_KEY);
  }
}

/** True when the timestamp is missing, unparseable, or at/before `now + skewMs`. */
export function isExpired(iso: string | undefined, now = Date.now(), skewMs = 0): boolean {
  const at = iso ? Date.parse(iso) : Number.NaN;
  return !Number.isFinite(at) || at - skewMs <= now;
}

/** Refresh 30 s early so a request never races the expiry. */
export function isAccessExpired(session: Session, now = Date.now(), skewMs = 30_000): boolean {
  return isExpired(session.expiresAt, now, skewMs);
}

export function isRefreshExpired(session: Session, now = Date.now()): boolean {
  return isExpired(session.refreshExpiresAt, now);
}

/** Sign-out in another tab fires a `storage` event here (FR-14 groundwork). */
export function subscribeToSession(onChange: () => void): () => void {
  const handler = (event: StorageEvent) => {
    if (event.key === null || event.key === SESSION_STORAGE_KEY) onChange();
  };

  window.addEventListener('storage', handler);
  return () => window.removeEventListener('storage', handler);
}
