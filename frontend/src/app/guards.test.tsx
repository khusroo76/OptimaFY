import { act, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { AuthProvider } from '@/app/AuthProvider';
import { RequireAuth, RequireGuest, RequirePermission } from '@/app/guards';
import { SESSION_STORAGE_KEY, clearSession, saveSession, type Session } from '@/services/session';
import type { SignInUser } from '@/types/api';

/**
 * The guards run against the real `AuthProvider`, so these tests exercise the shipped `can()`
 * rule (permission code or super admin) rather than a stubbed one. A session is seeded in
 * sessionStorage with a far-future expiry, which is what the provider reads on boot.
 */

function staff(overrides: Partial<SignInUser> = {}): SignInUser {
  return {
    userId: 'u-1',
    userType: 'Internal',
    isSuperAdmin: false,
    employeeCode: 'EMP-1001',
    employeeName: 'Nadia Admin',
    roleCodes: [],
    permissions: [],
    orgUnitId: null,
    ...overrides,
  };
}

function sessionFor(user: SignInUser): Session {
  return {
    accessToken: 'access-token-value',
    tokenType: 'Bearer',
    expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    sessionId: 's-1',
    refreshToken: 'refresh-token-value',
    refreshExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
    user,
    remember: false,
  };
}

function renderGuarded(initialEntry: string, permission = 'clients.reports.read') {
  return render(
    <AuthProvider>
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route
            path="/dashboard"
            element={
              <RequireAuth>
                <RequirePermission permission={permission}>
                  <div>Protected admin board</div>
                </RequirePermission>
              </RequireAuth>
            }
          />
          <Route
            path="/login"
            element={
              <RequireGuest>
                <div>Staff sign-in</div>
              </RequireGuest>
            }
          />
          <Route path="/kam" element={<div>KAM board</div>} />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

describe('RequirePermission', () => {
  it('renders the screen when the signed-in user holds the code', async () => {
    saveSession(sessionFor(staff({ permissions: ['clients.reports.read'] })));

    renderGuarded('/dashboard');

    expect(await screen.findByText('Protected admin board')).toBeInTheDocument();
    expect(screen.queryByText('Not available for your role')).toBeNull();
  });

  it('shows the shared role notice instead of the screen when the code is missing', async () => {
    saveSession(sessionFor(staff({ permissions: ['clients.read'] })));

    renderGuarded('/dashboard');

    expect(await screen.findByText('Not available for your role')).toBeInTheDocument();
    expect(screen.getByText('This screen needs the clients.reports.read permission.')).toBeInTheDocument();
    expect(screen.queryByText('Protected admin board')).toBeNull();
  });

  it('lets a super admin through without the explicit code', async () => {
    saveSession(sessionFor(staff({ isSuperAdmin: true, permissions: [] })));

    renderGuarded('/dashboard');

    expect(await screen.findByText('Protected admin board')).toBeInTheDocument();
  });
});

describe('RequireAuth', () => {
  it('sends an anonymous visitor to sign-in', async () => {
    renderGuarded('/dashboard');

    expect(await screen.findByText('Staff sign-in')).toBeInTheDocument();
    expect(screen.queryByText('Protected admin board')).toBeNull();
  });
});

describe('cross-tab sign-out', () => {
  it('sends this tab back to sign-in when another tab clears the session', async () => {
    saveSession(sessionFor(staff({ permissions: ['clients.reports.read'] })));

    renderGuarded('/dashboard');

    expect(await screen.findByText('Protected admin board')).toBeInTheDocument();

    act(() => {
      clearSession();
      window.dispatchEvent(new StorageEvent('storage', { key: SESSION_STORAGE_KEY }));
    });

    expect(await screen.findByText('Staff sign-in')).toBeInTheDocument();
    expect(screen.queryByText('Protected admin board')).toBeNull();
  });
});

describe('RequireGuest', () => {
  it('sends a signed-in user on to their landing board', async () => {
    saveSession(sessionFor(staff({ roleCodes: ['key_account_manager'] })));

    renderGuarded('/login');

    expect(await screen.findByText('KAM board')).toBeInTheDocument();
    expect(screen.queryByText('Staff sign-in')).toBeNull();
  });

  it('keeps the sign-in screen for an anonymous visitor', async () => {
    renderGuarded('/login');

    expect(await screen.findByText('Staff sign-in')).toBeInTheDocument();
  });
});
