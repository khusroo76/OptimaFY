import { beforeEach, describe, expect, it, vi } from 'vitest';
import { coreApi } from '@/services/coreApi';
import { api, ApiError } from '@/services/http';
import type { OnboardingReport, V1Page, ClientListRow } from '@/types/api';

vi.mock('@/services/http', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/services/http')>();
  return { ...actual, api: { get: vi.fn() } };
});

type GetMock = { mockReset: () => void; mockResolvedValue: (value: unknown) => void };
const get = api.get as unknown as GetMock;

const report: OnboardingReport = {
  draft: 2,
  submitted: 1,
  rejected: 0,
  approved: 1,
  published: 3,
  total: 7,
  awaitingReview: 1,
  liveWithUnpublishedChanges: 1,
  activePackages: 4,
  pricedCurrencies: 2,
};

const emptyPage: V1Page<ClientListRow> = {
  items: [],
  pagination: { pageNumber: 1, pageSize: 3, totalRecords: 0, totalPages: 0 },
};

describe('coreApi', () => {
  // Braced on purpose: `mockReset()` returns the mock, and Vitest treats a function returned from
  // `beforeEach` as a teardown hook — it would call the mock after the test.
  beforeEach(() => {
    get.mockReset();
  });

  it('unwraps the onboarding report envelope', async () => {
    get.mockResolvedValue({ status: 200, data: { success: true, message: 'OK', data: report } });

    await expect(coreApi.onboardingReport()).resolves.toEqual({ data: report, message: 'OK' });
    expect(get).toHaveBeenCalledWith('/api/v1/core/reports/onboarding');
  });

  it('passes the client list query and returns the v1 page as-is', async () => {
    get.mockResolvedValue({ status: 200, data: { success: true, message: 'OK', data: emptyPage } });

    await expect(coreApi.clients({ pageNumber: 1, pageSize: 3, sort: 'updatedAt', direction: 'desc' })).resolves.toEqual({
      data: emptyPage,
      message: 'OK',
    });
    expect(get).toHaveBeenCalledWith('/api/v1/core/clients', {
      params: { pageNumber: 1, pageSize: 3, sort: 'updatedAt', direction: 'desc' },
    });
  });

  it('binds the staff read with roleCode, not role', async () => {
    get.mockResolvedValue({ status: 200, data: { success: true, message: 'OK', data: emptyPage } });

    await coreApi.users({ roleCode: 'validation_agent', pageSize: 25 });

    expect(get).toHaveBeenCalledWith('/api/v1/core/users', {
      params: { roleCode: 'validation_agent', pageSize: 25 },
    });
  });

  it('surfaces a failure envelope as an ApiError with the server code', async () => {
    get.mockResolvedValue({
      status: 403,
      data: {
        success: false,
        message: 'Missing permission.',
        errors: [{ field: null, code: 'forbidden', message: 'Missing permission.' }],
      },
    });

    await expect(coreApi.audit({ pageNumber: 1, pageSize: 10 })).rejects.toMatchObject({
      name: 'ApiError',
      status: 403,
      code: 'forbidden',
    });
    await expect(coreApi.audit({})).rejects.toBeInstanceOf(ApiError);
  });
});
