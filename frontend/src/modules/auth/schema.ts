import type { TFunction } from 'i18next';
import { z } from 'zod';

export const userTypes = ['Internal', 'Pro', 'Applicant'] as const;

/** `LoginRequest`: userType, identifier, password (+ remember-me, which stays client-side). */
export function loginSchema(t: TFunction) {
  return z.object({
    userType: z.enum(userTypes),
    identifier: z
      .string()
      .trim()
      .min(1, t('auth.identifierRequired'))
      .max(64, t('auth.identifierRequired')),
    password: z.string().min(1, t('auth.passwordRequired')).max(128, t('auth.passwordRequired')),
    remember: z.boolean(),
  });
}

export type LoginFormValues = z.infer<ReturnType<typeof loginSchema>>;

/** The one-time code is exactly 6 digits; anything else never reaches the host. */
export function otpSchema(t: TFunction) {
  return z.object({
    code: z
      .string()
      .trim()
      .min(1, t('auth.otp.codeRequired'))
      .regex(/^\d{6}$/, t('auth.otp.codeFormat')),
  });
}

export type OtpFormValues = z.infer<ReturnType<typeof otpSchema>>;
