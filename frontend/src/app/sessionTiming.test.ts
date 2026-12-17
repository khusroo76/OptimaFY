import { describe, expect, it } from 'vitest';
import {
  IDLE_LIMIT_MS,
  IDLE_WARN_MS,
  REFRESH_LEAD_MS,
  idleMinutesLeft,
  idlePhase,
  msUntilRefresh,
} from '@/app/sessionTiming';

/**
 * FR-14 timing rules. All three helpers are pure so the windows can be pinned without a clock.
 */

const T0 = Date.UTC(2026, 0, 1, 9, 0, 0);
const MINUTE = 60_000;

describe('idle timing constants', () => {
  it('warns 5 minutes before the 30-minute idle sign-out and refreshes 1 minute before expiry', () => {
    expect(IDLE_LIMIT_MS).toBe(30 * MINUTE);
    expect(IDLE_WARN_MS).toBe(5 * MINUTE);
    expect(REFRESH_LEAD_MS).toBe(MINUTE);
  });
});

describe('idlePhase', () => {
  it('is active right after activity and just before the warning window', () => {
    expect(idlePhase(T0, T0)).toBe('active');
    expect(idlePhase(T0, T0 + (IDLE_LIMIT_MS - IDLE_WARN_MS) - 1)).toBe('active');
  });

  it('warns from 25 idle minutes up to the limit', () => {
    expect(idlePhase(T0, T0 + (IDLE_LIMIT_MS - IDLE_WARN_MS))).toBe('warning');
    expect(idlePhase(T0, T0 + IDLE_LIMIT_MS - 1)).toBe('warning');
  });

  it('expires at the idle limit and stays expired afterwards', () => {
    expect(idlePhase(T0, T0 + IDLE_LIMIT_MS)).toBe('expired');
    expect(idlePhase(T0, T0 + 3 * IDLE_LIMIT_MS)).toBe('expired');
  });
});

describe('idleMinutesLeft', () => {
  it('counts whole minutes up, never below zero', () => {
    expect(idleMinutesLeft(T0, T0)).toBe(30);
    expect(idleMinutesLeft(T0, T0 + 25 * MINUTE + 1_000)).toBe(5);
    expect(idleMinutesLeft(T0, T0 + 29 * MINUTE + 30_000)).toBe(1);
    expect(idleMinutesLeft(T0, T0 + IDLE_LIMIT_MS)).toBe(0);
    expect(idleMinutesLeft(T0, T0 + 2 * IDLE_LIMIT_MS)).toBe(0);
  });
});

describe('msUntilRefresh', () => {
  it('fires the refresh one minute before the access token expires', () => {
    const expiresAt = new Date(T0 + 15 * MINUTE).toISOString();

    expect(msUntilRefresh(expiresAt, T0)).toBe(14 * MINUTE);
  });

  it('floors at zero when the session is already inside the lead window', () => {
    const expiresAt = new Date(T0 + 30_000).toISOString();

    expect(msUntilRefresh(expiresAt, T0)).toBe(0);
  });

  it('returns null for a missing or unreadable timestamp', () => {
    expect(msUntilRefresh(undefined, T0)).toBeNull();
    expect(msUntilRefresh('not-a-date', T0)).toBeNull();
  });

  it('honours a caller-supplied lead', () => {
    const expiresAt = new Date(T0 + 10 * MINUTE).toISOString();

    expect(msUntilRefresh(expiresAt, T0, 5 * MINUTE)).toBe(5 * MINUTE);
  });
});
