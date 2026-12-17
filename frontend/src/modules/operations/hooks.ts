import { useQuery } from '@tanstack/react-query';
import { useAuth } from '@/app/AuthProvider';
import { coreApi } from '@/services/coreApi';
import { operationsApi } from '@/services/operationsApi';
import type { SignInUser } from '@/types/api';

/**
 * Roles the host's `CaseDeskRead` policy admits to `GET /api/cases` (see
 * `OptimaFY.Core/Security/SecurityExtensions.cs`): the validation desk, the administrator and the
 * key account manager. `team_leader` and `imt_agent` hold the staff token but not that policy, so
 * the case tiles are not even requested for them — they read the insufficiencies board instead.
 */
const CASE_DESK_ROLES = ['admin', 'validation_agent', 'key_account_manager'] as const;

export function canReadCaseDesk(user: SignInUser | null): boolean {
  if (!user) return false;
  return user.isSuperAdmin || user.roleCodes.some((role) => (CASE_DESK_ROLES as readonly string[]).includes(role));
}

/** Per-board query keys, so `/operations` never collides with the admin or KAM caches. */
export const operationsKeys = {
  totalCases: ['operations', 'cases', 'total'] as const,
  completedCases: ['operations', 'cases', 'completed'] as const,
  verification: ['operations', 'cases', 'in-progress'] as const,
  pending: ['operations', 'cases', 'pending'] as const,
  myWorklist: (userId: string) => ['operations', 'cases', 'mine', userId] as const,
  openInsufficiencies: ['operations', 'insufficiencies', 'open'] as const,
  qa: ['operations', 'insufficiencies', 'qa'] as const,
  unassigned: ['operations', 'insufficiencies', 'unassigned'] as const,
  teamCaseload: ['operations', 'users', 'validation-agents'] as const,
};

const COUNT_PARAMS = { page: 1, pageSize: 1 } as const;

/** FR-DO-01: total cases in the desk scope (`totalCount` of a one-row page). */
export function useTotalCases() {
  const { user } = useAuth();
  return useQuery({
    queryKey: operationsKeys.totalCases,
    queryFn: () => operationsApi.cases(COUNT_PARAMS),
    enabled: canReadCaseDesk(user),
    staleTime: 30_000,
  });
}

/** FR-DO-06: completed cases — the endpoint's only "closed" filter is `open=false`. */
export function useCompletedCases() {
  const { user } = useAuth();
  return useQuery({
    queryKey: operationsKeys.completedCases,
    queryFn: () => operationsApi.cases({ ...COUNT_PARAMS, open: false }),
    enabled: canReadCaseDesk(user),
    staleTime: 30_000,
  });
}

/**
 * FR-DO-04: verification in progress. The roadmap names a `status` filter, which the list endpoint
 * does not bind (gap B6), so the live `InProgress` stage is the closest server-side count and the
 * aggregate stays composed (gap B5).
 */
export function useVerificationInProgress() {
  const { user } = useAuth();
  return useQuery({
    queryKey: operationsKeys.verification,
    queryFn: () => operationsApi.cases({ ...COUNT_PARAMS, stage: 'InProgress' }),
    enabled: canReadCaseDesk(user),
    staleTime: 30_000,
  });
}

/**
 * FR-DO-02 (`totalCount`) and FR-DO-11 (the rows): applications in the `Pending` stage, waiting on
 * the applicant. One read feeds both the tile and the table.
 */
export function usePendingCases() {
  const { user } = useAuth();
  return useQuery({
    queryKey: operationsKeys.pending,
    queryFn: () => operationsApi.cases({ page: 1, pageSize: 25, stage: 'Pending' }),
    enabled: canReadCaseDesk(user),
    staleTime: 30_000,
  });
}

/** FR-DO-08: the signed-in agent's open cases. Nothing fires without a user id. */
export function useMyWorklist() {
  const { user } = useAuth();
  const userId = user?.userId ?? '';
  return useQuery({
    queryKey: operationsKeys.myWorklist(userId),
    queryFn: () => operationsApi.cases({ page: 1, pageSize: 25, open: true, ownerAgentId: userId }),
    enabled: canReadCaseDesk(user) && userId !== '',
    staleTime: 30_000,
  });
}

/**
 * FR-DO-03 (`totals.open`) and FR-DO-07 (`totals.byBand`): the open insufficiencies totals. The
 * engine returns the totals for the whole filtered set, so a one-row page is enough.
 */
export function useOpenInsufficiencies() {
  return useQuery({
    queryKey: operationsKeys.openInsufficiencies,
    queryFn: () => operationsApi.insufficiencies({ ...COUNT_PARAMS, open: true }),
    staleTime: 30_000,
  });
}

/** FR-DO-05: insufficiencies handed to QA (`status` is repeatable on the host). */
export function useQaInsufficiencies() {
  return useQuery({
    queryKey: operationsKeys.qa,
    queryFn: () => operationsApi.insufficiencies({ ...COUNT_PARAMS, status: 'HandedToQa' }),
    staleTime: 30_000,
  });
}

/** FR-DO-09: the unassigned open insufficiencies the triage column works through. */
export function useUnassignedInsufficiencies() {
  return useQuery({
    queryKey: operationsKeys.unassigned,
    queryFn: () => operationsApi.insufficiencies({ page: 1, pageSize: 25, unassigned: true, open: true }),
    staleTime: 30_000,
  });
}

/**
 * FR-DO-10: the team caseload board (`openCaseload` per row). Gated on `users.read`, the same
 * permission the host checks on `/api/v1/core/users`.
 */
export function useTeamCaseload() {
  const { can } = useAuth();
  return useQuery({
    queryKey: operationsKeys.teamCaseload,
    queryFn: async () =>
      (await coreApi.users({ roleCode: 'validation_agent', pageNumber: 1, pageSize: 50 })).data,
    enabled: can('users.read'),
    staleTime: 30_000,
  });
}
