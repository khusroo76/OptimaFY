/**
 * FR-14 timing rules, kept pure so the tests can pin them. The browser measures idleness; the host
 * still owns token expiry — the access token is refreshed before `expiresAt` so an open screen
 * never 401s mid-task.
 */

/** The idle warning appears after 25 idle minutes (5 minutes before the sign-out at 30). */
export const IDLE_WARN_MS = 5 * 60_000;
/** Idle minutes before the client signs the user out. */
export const IDLE_LIMIT_MS = 30 * 60_000;
/** Refresh the access token this long before `expiresAt`. */
export const REFRESH_LEAD_MS = 60_000;

export type IdlePhase = 'active' | 'warning' | 'expired';

/** Which idle phase `lastActivity` is in at `now`. */
export function idlePhase(lastActivity: number, now: number): IdlePhase {
  const idleFor = now - lastActivity;
  if (idleFor >= IDLE_LIMIT_MS) return 'expired';
  if (idleFor >= IDLE_LIMIT_MS - IDLE_WARN_MS) return 'warning';
  return 'active';
}

/** Whole minutes left before the idle sign-out, rounded up and never negative. */
export function idleMinutesLeft(lastActivity: number, now: number): number {
  return Math.max(0, Math.ceil((IDLE_LIMIT_MS - (now - lastActivity)) / 60_000));
}

/**
 * Delay before the proactive refresh timer fires: `expiresAt` minus `leadMs`, floored at 0 so a
 * session that is already inside the lead window refreshes at once. `null` when the timestamp is
 * unreadable (nothing to schedule).
 */
export function msUntilRefresh(expiresAt: string | undefined, now: number, leadMs = REFRESH_LEAD_MS): number | null {
  const expires = expiresAt ? Date.parse(expiresAt) : Number.NaN;
  if (!Number.isFinite(expires)) return null;
  return Math.max(0, expires - now - leadMs);
}
