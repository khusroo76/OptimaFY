import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthProvider } from '@/app/AuthProvider';
import { RequireAuth, RequireGuest } from '@/app/guards';
import { LoginPage } from '@/modules/auth/pages/LoginPage';
import { VerifyOtpPage } from '@/modules/auth/pages/VerifyOtpPage';
import { HomePage } from '@/modules/home/pages/HomePage';
import { authApi } from '@/services/authApi';
import { ApiError } from '@/services/http';
import { SESSION_STORAGE_KEY, loadSession } from '@/services/session';
import type { SignInResult, SignInUser } from '@/types/api';

vi.mock('@/services/authApi', () => ({
  authApi: {
    login: vi.fn(),
    verifyOtp: vi.fn(),
    logout: vi.fn().mockResolvedValue(undefined),
    passwordPolicy: vi.fn(),
  },
}));

const login = vi.mocked(authApi.login);
const verifyOtp = vi.mocked(authApi.verifyOtp);

const staffUser: SignInUser = {
  userId: 'u-1',
  userType: 'Internal',
  isSuperAdmin: true,
  employeeCode: 'EMP-1001',
  employeeName: 'Nadia Admin',
  roleCodes: ['admin'],
  permissions: ['clients.reports.read'],
  orgUnitId: null,
};

function signInResult(overrides: Partial<SignInResult> = {}): SignInResult {
  return {
    accessToken: 'access-token-value',
    tokenType: 'Bearer',
    expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    user: staffUser,
    sessionId: 's-1',
    refreshToken: 'refresh-token-value',
    refreshExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
    otp: null,
    ...overrides,
  };
}

function renderAt(initialEntry: string) {
  return render(
    <AuthProvider>
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route
            path="/login"
            element={
              <RequireGuest>
                <LoginPage />
              </RequireGuest>
            }
          />
          <Route
            path="/login/verify"
            element={
              <RequireGuest>
                <VerifyOtpPage />
              </RequireGuest>
            }
          />
          <Route
            path="/home"
            element={
              <RequireAuth>
                <HomePage />
              </RequireAuth>
            }
          />
          {/* Wave 2 ships /dashboard, so the admin in these tests now lands there after sign-in. */}
          <Route
            path="/dashboard"
            element={
              <RequireAuth>
                <div>Admin dashboard landing</div>
              </RequireAuth>
            }
          />
        </Routes>
      </MemoryRouter>
    </AuthProvider>,
  );
}

async function fillCredentials(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Employee code'), 'EMP-1001');
  await user.type(screen.getByLabelText('Password'), 'OptimaFY#2026');
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('LoginPage', () => {
  beforeEach(() => {
    login.mockReset();
    verifyOtp.mockReset();
  });

  it('asks only for employee code and password (no user-type choice)', async () => {
    renderAt('/login');

    expect(await screen.findByLabelText('Employee code')).toBeInTheDocument();
    expect(screen.getByLabelText('Password')).toBeInTheDocument();
    expect(screen.queryByRole('combobox')).toBeNull();
    expect(screen.queryByText(/user type/i)).toBeNull();
  });

  it('shows validation copy instead of calling the host on an empty form', async () => {
    const user = userEvent.setup();
    renderAt('/login');

    await user.click(await screen.findByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Enter your employee code.')).toBeInTheDocument();
    expect(screen.getByText('Enter your password.')).toBeInTheDocument();
    expect(login).not.toHaveBeenCalled();
  });

  it('signs in without an OTP step when the host returns no challenge', async () => {
    const user = userEvent.setup();
    login.mockResolvedValue({ data: signInResult(), message: 'Signed in.' });
    renderAt('/login');

    await fillCredentials(user);

    expect(await screen.findByText('Admin dashboard landing')).toBeInTheDocument();
    expect(login).toHaveBeenCalledWith({
      userType: 'Internal',
      identifier: 'EMP-1001',
      password: 'OptimaFY#2026',
    });

    // Remember-me is off by default, so the session lives in sessionStorage only.
    expect(window.localStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
    expect(loadSession()?.accessToken).toBe('access-token-value');

    // Tokens are storage, not UI.
    expect(screen.queryByText(/access-token-value/)).toBeNull();
    expect(screen.queryByText(/refresh-token-value/)).toBeNull();
  });

  it('shows localized copy for invalid_credentials', async () => {
    const user = userEvent.setup();
    login.mockRejectedValue(new ApiError(400, 'invalid_credentials', 'Invalid credentials.'));
    renderAt('/login');

    await fillCredentials(user);

    expect(await screen.findByText('The identifier or password is incorrect.')).toBeInTheDocument();
    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('opens the OTP step only when the host echoes a challenge, and never shows the code', async () => {
    const user = userEvent.setup();
    login.mockResolvedValue({
      data: signInResult({
        otp: {
          challengeId: 'ch-1',
          code: '424242',
          expiresAt: new Date(Date.now() + 300_000).toISOString(),
          expiresInSeconds: 300,
        },
      }),
      message: 'Challenge issued.',
    });
    verifyOtp.mockResolvedValue({ data: signInResult(), message: 'Signed in.' });
    renderAt('/login');

    await fillCredentials(user);

    expect(await screen.findByRole('heading', { name: 'One-time code' })).toBeInTheDocument();
    expect(screen.queryByText(/424242/)).toBeNull();
    expect(screen.queryByText(/ch-1/)).toBeNull();
    expect(window.sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();

    await user.type(screen.getByRole('textbox', { name: 'One-time code' }), '424242');
    await user.click(screen.getByRole('button', { name: 'Verify and continue' }));

    expect(await screen.findByText('Admin dashboard landing')).toBeInTheDocument();
    expect(verifyOtp).toHaveBeenCalledWith('ch-1', '424242');
  });

  it('explains an incorrect OTP code without leaving the step', async () => {
    const user = userEvent.setup();
    login.mockResolvedValue({
      data: signInResult({
        otp: {
          challengeId: 'ch-2',
          expiresAt: new Date(Date.now() + 300_000).toISOString(),
          expiresInSeconds: 300,
        },
      }),
      message: 'Challenge issued.',
    });
    verifyOtp.mockRejectedValue(new ApiError(400, 'otp_invalid', 'Invalid code.'));
    renderAt('/login');

    await fillCredentials(user);
    await screen.findByRole('heading', { name: 'One-time code' });

    await user.type(screen.getByRole('textbox', { name: 'One-time code' }), '111111');
    await user.click(screen.getByRole('button', { name: 'Verify and continue' }));

    expect(
      await screen.findByText('That code is not correct. Check the digits and try again.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'One-time code' })).toBeInTheDocument();
  });

  it('returns the user to the page they asked for once signed in', async () => {
    const user = userEvent.setup();
    login.mockResolvedValue({ data: signInResult(), message: 'Signed in.' });
    renderAt('/home');

    // An anonymous visit to /home bounces to /login.
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument();

    await fillCredentials(user);

    expect(await screen.findByText('Welcome, Nadia Admin')).toBeInTheDocument();
  });
});
