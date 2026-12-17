import type { AxiosResponse } from 'axios';
import { api, toApiError } from '@/services/http';
import type {
  CaseListRow,
  CaseStage,
  EnginePage,
  InsufficiencyListRow,
  InsufficiencyPage,
  SlaBand,
} from '@/types/api';

/**
 * Query for `GET /api/cases` (CaseEngine). `CaseEndpoints.ListAsync` binds exactly these: `stage`,
 * `ownerAgentId`, `applicantId`, `open`, `page`, `pageSize`. There is no `status` filter and no
 * `/api/cases/summary` aggregate yet (gap B5).
 */
export interface CaseListParams {
  page?: number;
  pageSize?: number;
  stage?: CaseStage;
  ownerAgentId?: string;
  applicantId?: string;
  open?: boolean;
}

/** Query for `GET /api/insufficiencies` — `status` and `band` are repeatable on the host. */
export interface InsufficiencyListParams {
  page?: number;
  pageSize?: number;
  open?: boolean;
  unassigned?: boolean;
  status?: string | string[];
  band?: SlaBand | SlaBand[];
  type?: string[];
  assignedTo?: string;
  caseId?: string;
  referenceNumber?: string;
  sort?: string;
  order?: 'asc' | 'desc';
}

/** The spoke engines answer a bare page, not the `/api/v1` envelope: unwrap `response.data` as-is. */
async function barePage<T>(request: Promise<AxiosResponse<T>>): Promise<T> {
  try {
    const response = await request;
    return response.data;
  } catch (error) {
    throw toApiError(error);
  }
}

/**
 * CaseEngine and InsuffEngine reads the operations dashboard composes (FR-DO-01 … FR-DO-12).
 * These routes live outside `/api/v1` on the gateway, so they return the engine page shape.
 */
export const operationsApi = {
  cases: (params: CaseListParams = {}) => barePage<EnginePage<CaseListRow>>(api.get('/api/cases', { params })),

  insufficiencies: (params: InsufficiencyListParams = {}) =>
    barePage<InsufficiencyPage>(api.get('/api/insufficiencies', { params })),
};

export type { InsufficiencyListRow };
