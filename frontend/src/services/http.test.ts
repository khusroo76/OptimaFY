import { describe, expect, it } from 'vitest';
import { ApiError, refreshSession, toApiError, unwrapEnvelope } from '@/services/http';
import type { V1Envelope } from '@/types/api';

function axiosError(status: number, data: unknown, headers: Record<string, string> = {}) {
  return Object.assign(new Error('Request failed'), {
    isAxiosError: true,
    response: { status, data, headers },
  });
}

describe('unwrapEnvelope', () => {
  it('returns data and message on success', () => {
    const body: V1Envelope<{ id: string }> = { success: true, message: 'Signed in.', data: { id: 'u-1' } };

    expect(unwrapEnvelope(200, body)).toEqual({ data: { id: 'u-1' }, message: 'Signed in.' });
  });

  it('throws the first error code from a failure envelope', () => {
    const body: V1Envelope<never> = {
      success: false,
      message: 'Invalid credentials.',
      errors: [{ field: 'identifier', code: 'invalid_credentials', message: 'Invalid credentials.' }],
    };

    let caught: unknown;
    try {
      unwrapEnvelope(400, body);
    } catch (error) {
      caught = error;
    }

    expect(caught).toBeInstanceOf(ApiError);
    expect((caught as ApiError).status).toBe(400);
    expect((caught as ApiError).code).toBe('invalid_credentials');
    expect((caught as ApiError).message).toBe('Invalid credentials.');
    expect((caught as ApiError).fieldError('identifier')).toBe('Invalid credentials.');
  });

  it('rejects a body that is not an envelope', () => {
    expect(() => unwrapEnvelope(502, null)).toThrowError(ApiError);
    try {
      unwrapEnvelope(502, undefined);
    } catch (error) {
      expect((error as ApiError).code).toBe('unexpected_response');
    }
  });
});

describe('toApiError', () => {
  it('passes an ApiError through unchanged', () => {
    const original = new ApiError(401, 'invalid_token', 'expired');
    expect(toApiError(original)).toBe(original);
  });

  it('maps a response envelope to an ApiError with field helpers', () => {
    const mapped = toApiError(
      axiosError(
        400,
        {
          success: false,
          message: 'Validation failed.',
          errors: [
            { field: 'password', code: 'too_short', message: 'Password is too short.' },
            { field: 'identifier', code: 'required', message: 'Identifier is required.' },
          ],
        },
        { 'x-correlation-id': 'corr-123' },
      ),
    );

    expect(mapped.status).toBe(400);
    expect(mapped.code).toBe('too_short');
    expect(mapped.errors).toHaveLength(2);
    expect(mapped.correlationId).toBe('corr-123');
    expect(mapped.fieldCode('identifier')).toBe('required');
    expect(mapped.fieldError('identifier')).toBe('Identifier is required.');
    expect(mapped.fieldError('userType')).toBeUndefined();
  });

  it('falls back to the http status code when the body carries no errors', () => {
    const mapped = toApiError(axiosError(503, { success: false, message: 'Service unavailable.' }));

    expect(mapped.code).toBe('http_503');
    expect(mapped.message).toBe('Service unavailable.');
  });

  it('reports a transport failure as network_error', () => {
    const mapped = toApiError(Object.assign(new Error('connect ECONNREFUSED'), { isAxiosError: true }));

    expect(mapped.status).toBe(0);
    expect(mapped.code).toBe('network_error');
    expect(mapped.message).toBe('connect ECONNREFUSED');
  });

  it('wraps a plain Error as unknown_error', () => {
    const mapped = toApiError(new Error('boom'));
    expect(mapped.code).toBe('unknown_error');
    expect(mapped.message).toBe('boom');
  });
});

describe('refreshSession', () => {
  it('fails without a stored refresh token', async () => {
    await expect(refreshSession()).rejects.toMatchObject({
      status: 401,
      code: 'refresh_token_invalid',
    });
  });
});
