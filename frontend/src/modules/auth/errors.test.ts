import type { TFunction } from 'i18next';
import { describe, expect, it } from 'vitest';
import i18n from '@/i18n';
import { mapAuthFieldErrors, translateAuthError } from '@/modules/auth/errors';
import { ApiError } from '@/services/http';

const t = i18n.t as TFunction;

describe('translateAuthError', () => {
  it('translates known sign-in codes', () => {
    expect(translateAuthError(t, 'signin', { code: 'invalid_credentials' })).toBe(
      'The identifier or password is incorrect.',
    );
    expect(translateAuthError(t, 'signin', { code: 'account_locked' })).toContain('locked');
  });

  it('translates known otp codes', () => {
    expect(translateAuthError(t, 'otp', { code: 'otp_expired' })).toContain('expired');
    expect(translateAuthError(t, 'otp', { code: 'otp_attempts_exceeded' })).toContain('Too many attempts');
  });

  it('falls back to the server message for an unknown code', () => {
    expect(translateAuthError(t, 'signin', { code: 'brand_new_code', message: 'Server said no.' })).toBe(
      'Server said no.',
    );
  });

  it('falls back to generic copy when there is neither a known code nor a message', () => {
    expect(translateAuthError(t, 'signin', {})).toBe('Sign-in failed. Try again.');
    expect(translateAuthError(t, 'otp', { code: 'brand_new_code' })).toBe('Verification failed. Try again.');
  });
});

describe('mapAuthFieldErrors', () => {
  it('maps only the fields the host flagged', () => {
    const error = new ApiError(400, 'validation_failed', 'Validation failed.', [
      { field: 'identifier', code: 'required', message: 'Identifier is required.' },
    ]);

    expect(mapAuthFieldErrors(t, 'signin', error, ['identifier', 'password'])).toEqual([
      { field: 'identifier', message: 'Identifier is required.' },
    ]);
  });

  it('prefers localized copy when the field code is known', () => {
    const error = new ApiError(400, 'otp_invalid', 'Bad code', [{ field: 'otp', code: 'otp_invalid', message: 'raw' }]);

    expect(mapAuthFieldErrors(t, 'otp', error, ['otp'])).toEqual([
      { field: 'otp', message: 'That code is not correct. Check the digits and try again.' },
    ]);
  });
});
