import { api, v1Request } from '@/services/http';
import type { AuditEntry, ClientListRow, OnboardingReport, StaffListRow, V1Page } from '@/types/api';

/**
 * Query for `GET /api/v1/core/clients`. Only the parameters the host actually binds are listed
 * (see `V1ClientEndpoints`); there is no `onboardingStatus` filter yet (gap B4).
 */
export interface ClientListParams {
  pageNumber?: number;
  pageSize?: number;
  search?: string;
  status?: string;
  kamAgentId?: string;
  sort?: 'clientCode' | 'clientName' | 'createdAt' | 'updatedAt' | 'serviceProvider' | 'paymentGateway';
  direction?: 'asc' | 'desc';
}

/** Query for `GET /api/v1/core/audit` (FR-DA-11). */
export interface AuditListParams {
  pageNumber?: number;
  pageSize?: number;
  entityType?: string;
  entityId?: string;
  action?: string;
}

/** Query for `GET /api/v1/core/users` — `roleCode`, not `role` (FR-DO-10). */
export interface UserListParams {
  pageNumber?: number;
  pageSize?: number;
  search?: string;
  roleCode?: string;
  status?: string;
}

/**
 * OptimumCore reads the Wave 2 dashboards compose. There is no dashboard endpoint: each call returns
 * one list or the onboarding report and the screen assembles its tiles. Every call resolves through
 * `v1Request`, so failures arrive as `ApiError` like the auth calls do.
 */
export const coreApi = {
  /** FR-DA-01 … FR-DA-07, FR-DA-10, FR-DA-13, FR-DK-01 … FR-DK-06. */
  onboardingReport: () => v1Request<OnboardingReport>(api.get('/api/v1/core/reports/onboarding')),

  /** FR-DA-08 recently updated clients. */
  clients: (params: ClientListParams = {}) =>
    v1Request<V1Page<ClientListRow>>(api.get('/api/v1/core/clients', { params })),

  /** FR-DA-11 recent activity feed. */
  audit: (params: AuditListParams = {}) => v1Request<V1Page<AuditEntry>>(api.get('/api/v1/core/audit', { params })),

  /** FR-DO-10 team caseload board. */
  users: (params: UserListParams = {}) => v1Request<V1Page<StaffListRow>>(api.get('/api/v1/core/users', { params })),
};
