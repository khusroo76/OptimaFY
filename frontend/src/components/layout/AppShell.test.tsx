import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AuthProvider } from '@/app/AuthProvider';
import { AppShell } from '@/components/layout/AppShell';
import { saveSession, type Session } from '@/services/session';
import type { SignInUser } from '@/types/api';

/**
 * The Wave 1 shell against the real `AuthProvider`: the sidebar renders only the entries the
 * signed-in user may open (FR-10), the breadcrumb comes from the same tree, and the topbar's
 * search and bell state their gaps instead of pretending to work.
 */

vi.mock('@/services/authApi', () => ({
  authApi: {
    login: vi.fn(),
    verifyOtp: vi.fn(),
    logout: vi.fn().mockResolvedValue({ data: null, message: 'OK' }),
  },
}));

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

function renderShell(initialEntry: string, user: SignInUser) {
  saveSession(sessionFor(user));
  return render(
    <AuthProvider>
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route element={<AppShell />}>
            <Route path="/home" element={<div>Home body</div>} />
            <Route path="/dashboard" element={<div>Dashboard body</div>} />
            <Route path="/kam" element={<div>KAM body</div>} />
            <Route path="/operations" element={<div>Operations body</div>} />
          </Route>
          <Route path="/login" element={<div>Sign-in screen</div>} />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

describe('AppShell', () => {
  afterEach(() => {
    sessionStorage.clear();
  });

  it('lists only the entries the signed-in user may open', async () => {
    renderShell('/kam', staff({ permissions: ['clients.read'] }));

    expect(await screen.findByText('KAM body')).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: 'Home' })).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: 'KAM' })).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: 'Operations' })).toBeInTheDocument();
    expect(screen.queryByRole('menuitem', { name: 'Dashboard' })).toBeNull();
  });

  it('keeps the permission-less operations entry for a user with no permission codes', async () => {
    renderShell('/operations', staff({ permissions: [] }));

    expect(await screen.findByText('Operations body')).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: 'Home' })).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: 'Operations' })).toBeInTheDocument();
    expect(screen.queryByRole('menuitem', { name: 'KAM' })).toBeNull();
    expect(screen.queryByRole('menuitem', { name: 'Dashboard' })).toBeNull();
  });

  it('groups the entries under the menu sections', async () => {
    renderShell('/home', staff({ permissions: ['clients.read'] }));

    expect(await screen.findByText('Home body')).toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Main navigation' })).toBeInTheDocument();
    expect(screen.getByText('Overview')).toBeInTheDocument();
    expect(screen.getByText('Dashboards')).toBeInTheDocument();
  });

  it('builds the breadcrumb from the menu tree and links the ancestors', async () => {
    renderShell('/dashboard', staff({ permissions: ['clients.reports.read'] }));

    expect(await screen.findByText('Dashboard body')).toBeInTheDocument();
    // "Dashboards" is both the sidebar group and the breadcrumb section; "Home" is the menu entry
    // plus the breadcrumb link; "Dashboard" is the menu entry plus the current crumb.
    expect(screen.getAllByText('Dashboards')).toHaveLength(2);
    expect(screen.getAllByText('Home')).toHaveLength(2);
    expect(screen.getAllByText('Dashboard')).toHaveLength(2);
    expect(screen.getByRole('link', { name: 'Home' })).toHaveAttribute('href', '/home');
  });

  it('navigates when a sidebar entry is clicked', async () => {
    renderShell('/home', staff({ permissions: [] }));

    expect(await screen.findByText('Home body')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('menuitem', { name: 'Operations' }));

    expect(await screen.findByText('Operations body')).toBeInTheDocument();
  });

  it('keeps the global search honestly disabled', async () => {
    renderShell('/home', staff());

    expect(await screen.findByText('Home body')).toBeInTheDocument();
    expect(screen.getByLabelText('Global search')).toBeDisabled();
  });

  it('opens the notifications bell on the B7 gap instead of sample notifications', async () => {
    renderShell('/home', staff());

    expect(await screen.findByText('Home body')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Notifications' }));

    expect(
      await screen.findByText(
        'There is no "my notifications" endpoint yet (backend gap B7); the bell fetches nothing.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('Sample')).toBeInTheDocument();
  });

  it('offers a skip link to the main region', async () => {
    renderShell('/home', staff());

    expect(await screen.findByText('Home body')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Skip to content' })).toHaveAttribute('href', '#of-main');
    expect(screen.getByRole('main')).toHaveAttribute('id', 'of-main');
  });

  it('signs the user out from the account menu and returns to sign-in', async () => {
    renderShell('/home', staff());

    expect(await screen.findByText('Home body')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Nadia Admin/ }));
    fireEvent.click(await screen.findByText('Sign out'));

    expect(await screen.findByText('Sign-in screen')).toBeInTheDocument();
    expect(sessionStorage.length).toBe(0);
  });
});
