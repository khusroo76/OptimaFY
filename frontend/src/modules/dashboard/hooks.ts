import { useQuery } from '@tanstack/react-query';
import { useAuth } from '@/app/AuthProvider';
import { coreApi, type AuditListParams, type ClientListParams } from '@/services/coreApi';

/**
 * Per-screen query keys. Each dashboard owns its prefix so a later KAM/operations refresh never
 * invalidates this board (and a mutation in another wave can target one board precisely).
 */
export const dashboardKeys = {
  onboardingReport: ['dashboard', 'admin', 'onboarding-report'] as const,
  recentClients: ['dashboard', 'admin', 'recent-clients'] as const,
  recentActivity: ['dashboard', 'admin', 'recent-activity'] as const,
};

/**
 * FR-DA-01 … FR-DA-07, FR-DA-10, FR-DA-13. Gated on `clients.reports.read`: a role without the code
 * fires no request at all, and the tiles stay blank instead of showing a 403 as a number.
 */
export function useOnboardingReport() {
  const { can } = useAuth();
  return useQuery({
    queryKey: dashboardKeys.onboardingReport,
    // `v1Request` resolves the `{ data, message }` envelope; the tile reads `data` only.
    queryFn: async () => (await coreApi.onboardingReport()).data,
    enabled: can('clients.reports.read'),
    staleTime: 30_000,
  });
}

/** FR-DA-08: the most recently updated clients, newest first. */
export function useRecentClients(params: ClientListParams) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...dashboardKeys.recentClients, params],
    queryFn: async () => (await coreApi.clients(params)).data,
    enabled: can('clients.read'),
    staleTime: 30_000,
  });
}

/** FR-DA-11: recent platform activity; only readers of the audit log issue the request. */
export function useRecentActivity(params: AuditListParams) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...dashboardKeys.recentActivity, params],
    queryFn: async () => (await coreApi.audit(params)).data,
    enabled: can('audit.read'),
    staleTime: 30_000,
  });
}
