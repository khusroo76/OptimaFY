import { env } from '@/config/env';
import { api, v1Request } from '@/services/http';
import type { PasswordPolicy, SignInResult } from '@/types/api';

export type LoginUserType = 'Internal' | 'Pro' | 'Applicant';

export interface PasswordLoginInput {
  userType: LoginUserType;
  identifier: string;
  password: string;
}

/**
 * The auth surface of OptimumCore. The password step raises an OTP challenge only when
 * `VITE_DEV_OTP_STEP=true` (sends `isDev: 1`); otherwise the host answers without `data.otp`
 * and the sign-in is complete. The OTP code is never read for display.
 */
export const authApi = {
  passwordPolicy: () => v1Request<PasswordPolicy>(api.get('/api/v1/core/auth/password-policy')),

  login: (input: PasswordLoginInput) =>
    v1Request<SignInResult>(
      api.post('/api/v1/core/auth/login', env.devOtpStep ? { ...input, isDev: 1 } : input),
    ),

  verifyOtp: (challengeId: string, otp: string) =>
    v1Request<SignInResult>(api.post('/api/v1/core/auth/verify-otp', { challengeId, otp })),

  logout: (refreshToken: string) => api.post('/api/v1/core/auth/logout', { refreshToken }),
};
