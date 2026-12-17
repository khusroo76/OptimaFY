import type { TFunction } from 'i18next';
import { describe, expect, it } from 'vitest';
import i18n from '@/i18n';
import { loginSchema, otpSchema } from '@/modules/auth/schema';

const t = i18n.t as TFunction;

describe('loginSchema', () => {
  it('requires an identifier and a password', () => {
    const result = loginSchema(t).safeParse({ userType: 'Internal', identifier: '   ', password: '', remember: false });

    expect(result.success).toBe(false);
    const messages = result.success ? [] : result.error.issues.map((issue) => issue.message);
    expect(messages).toContain('Enter your employee code.');
    expect(messages).toContain('Enter your password.');
  });

  it('trims the identifier and accepts the internal user type', () => {
    const result = loginSchema(t).parse({
      userType: 'Internal',
      identifier: '  EMP-1001 ',
      password: 'OptimaFY#2026',
      remember: true,
    });

    expect(result.identifier).toBe('EMP-1001');
    expect(result.remember).toBe(true);
  });

  it('rejects a user type outside the contract', () => {
    const result = loginSchema(t).safeParse({ userType: 'Vendor', identifier: 'EMP-1001', password: 'x', remember: false });
    expect(result.success).toBe(false);
  });
});

describe('otpSchema', () => {
  it('accepts exactly six digits', () => {
    expect(otpSchema(t).safeParse({ code: ' 123456 ' }).success).toBe(true);
  });

  it.each(['12345', '1234567', 'abcdef', ''])('rejects %j', (code) => {
    expect(otpSchema(t).safeParse({ code }).success).toBe(false);
  });
});
