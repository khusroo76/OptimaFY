import { describe, expect, it } from 'vitest';
import i18n from 'i18next';
import { queryErrorText } from '@/components/queryHelpers';
import { ApiError } from '@/services/http';

/**
 * FR-15 error copy: a 403 keeps the shared role line, a 5xx carries the server's correlation id so
 * the operator can quote it, and everything else states the failure the server actually reported.
 */

const t = i18n.t.bind(i18n);

describe('queryErrorText', () => {
  it('replaces a 403 with the shared role line instead of leaking the server message', () => {
    const error = new ApiError(403, 'forbidden', 'Missing permission clients.read');

    expect(queryErrorText(error, t)).toBe('Not available for your role');
  });

  it('appends the correlation id on a 5xx that carries one', () => {
    const error = new ApiError(500, 'internal_error', 'The request failed.', [], 'corr-1234');

    expect(queryErrorText(error, t)).toBe('The request failed. (reference corr-1234)');
  });

  it('keeps the server message alone when the 5xx has no correlation id', () => {
    const error = new ApiError(503, 'unavailable', 'The desk is unavailable.');

    expect(queryErrorText(error, t)).toBe('The desk is unavailable.');
  });

  it('does not append a reference for a 4xx other than 403', () => {
    const error = new ApiError(409, 'conflict', 'The client changed since it was loaded.', [], 'corr-9');

    expect(queryErrorText(error, t)).toBe('The client changed since it was loaded.');
  });

  it('falls back to the generic line for a failure that is not an ApiError', () => {
    expect(queryErrorText(new Error('boom'), t)).toBe('Something went wrong. Try again.');
  });
});
