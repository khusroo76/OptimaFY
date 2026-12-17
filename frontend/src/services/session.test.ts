import { describe, expect, it } from 'vitest';
import {
  SESSION_STORAGE_KEY,
  clearSession,
  isAccessExpired,
  isExpired,
  isRefreshExpired,
  loadSession,
  saveSession,
  sessionFromSignIn,
  type Session,
} from '@/services/session';
import type { SignInResult } from '@/types/api';

const signIn: SignInResult = {
  accessToken: 'access-token-value',
  tokenType: 'Bearer',
  expiresAt: '2026-01-01T11:00:00Z',
  user: {
    userId: 'u-1',
    userType: 'Internal',
    isSuperAdmin: true,
    employeeCode: 'EMP-1001',
    employeeName: 'Nadia Admin',
    roleCodes: ['admin'],
    permissions: ['clients.reports.read'],
    orgUnitId: null,
  },
  sessionId: 's-1',
  refreshToken: 'refresh-token-value',
  refreshExpiresAt: '2026-01-08T11:00:00Z',
  otp: null,
};

describe('session store', () => {
  it('maps the sign-in result and keeps the remember flag', () => {
    const session = sessionFromSignIn(signIn, true);
    expect(session.accessToken).toBe('access-token-value');
    expect(session.user.employeeCode).toBe('EMP-1001');
    expect(session.remember).toBe(true);
  });

  it('stores a remembered session in localStorage only', () => {
    saveSession(sessionFromSignIn(signIn, true));

    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).not.toBeNull();
    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(loadSession()?.user.employeeName).toBe('Nadia Admin');
  });

  it('stores a non-remembered session in sessionStorage only', () => {
    saveSession(sessionFromSignIn(signIn, false));

    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).not.toBeNull();
    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(loadSession()?.remember).toBe(false);
  });

  it('replaces the copy in the other storage', () => {
    saveSession(sessionFromSignIn(signIn, true));
    saveSession(sessionFromSignIn(signIn, false));

    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).not.toBeNull();
  });

  it('drops a corrupt record instead of throwing', () => {
    window.localStorage.setItem(SESSION_STORAGE_KEY, '{not json');

    expect(loadSession()).toBeNull();
    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('drops a record that is missing its tokens or user', () => {
    window.localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify({ remember: true }));

    expect(loadSession()).toBeNull();
    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('clears both storages', () => {
    saveSession(sessionFromSignIn(signIn, true));
    window.sessionStorage.setItem(SESSION_STORAGE_KEY, 'leftover');

    clearSession();

    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });
});

describe('session expiry', () => {
  const now = Date.parse('2026-01-01T10:00:00Z');

  it('treats a missing or unparseable timestamp as expired', () => {
    expect(isExpired(undefined, now)).toBe(true);
    expect(isExpired('not-a-date', now)).toBe(true);
  });

  it('honours the skew window', () => {
    expect(isExpired('2026-01-01T10:00:20Z', now, 30_000)).toBe(true);
    expect(isExpired('2026-01-01T10:00:40Z', now, 30_000)).toBe(false);
  });

  it('checks access and refresh expiry separately', () => {
    const session: Session = sessionFromSignIn(signIn, false);

    expect(isAccessExpired(session, Date.parse('2026-01-01T10:59:00Z'))).toBe(false);
    expect(isAccessExpired(session, Date.parse('2026-01-01T11:00:00Z'))).toBe(true);
    expect(isRefreshExpired(session, Date.parse('2026-01-01T11:00:00Z'))).toBe(false);
    expect(isRefreshExpired(session, Date.parse('2026-01-08T12:00:00Z'))).toBe(true);
  });
});
