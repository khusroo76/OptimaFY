import type { TFunction } from 'i18next';
import type { ApiError } from '@/services/http';

export type AuthErrorScope = 'signin' | 'otp';

interface ErrorLike {
  code?: string;
  message?: string;
}

function prefixFor(scope: AuthErrorScope): string {
  return scope === 'otp' ? 'auth.otp.errors' : 'auth.errors';
}

/**
 * Turn a server error code into localized copy. Known codes (`invalid_credentials`, `account_locked`,
 * `otp_expired`, …) win; an unknown code falls back to the server's own message, then to a generic one.
 */
export function translateAuthError(t: TFunction, scope: AuthErrorScope, error: ErrorLike): string {
  const prefix = prefixFor(scope);

  if (error.code) {
    const translated = t(`${prefix}.${error.code}`, { defaultValue: '' });
    if (translated) return translated;
  }
  if (error.message) return error.message;
  return t(`${prefix}.unknown`);
}

export interface MappedFieldError {
  field: string;
  message: string;
}

/** Pull per-field errors out of a V1 envelope so RHF can paint them under the right input. */
export function mapAuthFieldErrors(
  t: TFunction,
  scope: AuthErrorScope,
  error: Pick<ApiError, 'fieldCode' | 'fieldError'>,
  fields: readonly string[],
): MappedFieldError[] {
  const mapped: MappedFieldError[] = [];

  for (const field of fields) {
    const code = error.fieldCode(field);
    const message = error.fieldError(field);
    if (!code && !message) continue;
    mapped.push({ field, message: translateAuthError(t, scope, { code, message }) });
  }

  return mapped;
}
