import { beforeEach, describe, expect, it, vi } from 'vitest';
import { api, ApiError } from '@/services/http';
import { operationsApi } from '@/services/operationsApi';
import type { EnginePage, CaseListRow, InsufficiencyPage } from '@/types/api';

vi.mock('@/services/http', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/services/http')>();
  return { ...actual, api: { get: vi.fn() } };
});

type GetMock = {
  mockReset: () => void;
  mockResolvedValue: (value: unknown) => void;
  mockImplementation: (implementation: () => Promise<unknown>) => void;
};
const get = api.get as unknown as GetMock;

const casePage: EnginePage<CaseListRow> = { items: [], page: 1, pageSize: 1, totalCount: 0, totalPages: 0 };

const insuffPage: InsufficiencyPage = {
  items: [],
  page: 1,
  pageSize: 1,
  totalCount: 0,
  totalPages: 0,
  totals: { total: 0, open: 0, expired: 0, unassigned: 0, marked: 0, byBand: {}, byStatus: {} },
};

describe('operationsApi', () => {
  // Braced on purpose: `mockReset()` returns the mock, and Vitest treats a function returned from
  // `beforeEach` as a teardown hook — it would call the mock after the test.
  beforeEach(() => {
    get.mockReset();
  });

  it('returns the bare cases page without an envelope', async () => {
    get.mockResolvedValue({ data: casePage });

    await expect(operationsApi.cases({ stage: 'InProgress', page: 1, pageSize: 1 })).resolves.toEqual(casePage);
    expect(get).toHaveBeenCalledWith('/api/cases', {
      params: { stage: 'InProgress', page: 1, pageSize: 1 },
    });
  });

  it('returns the insufficiencies page including its totals block', async () => {
    get.mockResolvedValue({ data: insuffPage });

    await expect(operationsApi.insufficiencies({ open: true, pageSize: 1 })).resolves.toEqual(insuffPage);
    expect(get).toHaveBeenCalledWith('/api/insufficiencies', {
      params: { open: true, pageSize: 1 },
    });
  });

  it('normalises a refused engine call into an ApiError', async () => {
    // `async` + throw, not `Promise.reject(...)`: an eagerly created rejected promise is flagged as
    // an unhandled rejection before the caller attaches its handler.
    get.mockImplementation(async () => {
      throw Object.assign(new Error('Request failed'), {
        isAxiosError: true,
        response: { status: 403, data: { message: 'Forbidden.' }, headers: {} },
      });
    });

    let caught: unknown;
    try {
      await operationsApi.cases();
    } catch (error) {
      caught = error;
    }

    expect(caught).toBeInstanceOf(ApiError);
    expect((caught as ApiError).status).toBe(403);
    expect((caught as ApiError).code).toBe('http_403');
    expect((caught as ApiError).message).toBe('Forbidden.');
  });
});
