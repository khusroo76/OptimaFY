import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@/app/AuthProvider';
import { catalogueApi } from '@/services/catalogueApi';
import {
  clientsApi,
  type AddPersonalDataBody,
  type AuthorPackageBody,
  type CreateClientBody,
  type SetPriceBody,
  type UpdateClientBody,
  type UpdatePersonalDataBody,
} from '@/services/clientsApi';
import type { AuditListParams, ClientListParams } from '@/services/coreApi';
import { ApiError } from '@/services/http';

/**
 * Per-module query keys. Every client-scoped read hangs off `['clients','detail',id]` so one
 * invalidation after a write refreshes the workspace without touching the list cache.
 */
export const clientKeys = {
  all: ['clients'] as const,
  list: (params: ClientListParams) => ['clients', 'list', params] as const,
  detail: (clientId: string) => ['clients', 'detail', clientId] as const,
  counters: (clientId: string) => ['clients', 'detail', clientId, 'counters'] as const,
  configuration: (clientId: string, includeHistory: boolean) =>
    ['clients', 'detail', clientId, 'configuration', includeHistory] as const,
  packages: (clientId: string) => ['clients', 'detail', clientId, 'packages'] as const,
  personalData: (clientId: string, includeRetired: boolean) =>
    ['clients', 'detail', clientId, 'personal-data', includeRetired] as const,
  onboarding: (clientId: string) => ['clients', 'detail', clientId, 'onboarding'] as const,
  review: (clientId: string) => ['clients', 'detail', clientId, 'onboarding', 'review'] as const,
  onboardingHistory: (clientId: string) =>
    ['clients', 'detail', clientId, 'onboarding', 'history'] as const,
  publication: (clientId: string) =>
    ['clients', 'detail', clientId, 'onboarding', 'publication'] as const,
  audit: (clientId: string, params: AuditListParams) =>
    ['clients', 'detail', clientId, 'audit', params] as const,
  kam: ['clients', 'key-account-managers'] as const,
  countries: ['clients', 'lookups', 'countries'] as const,
  currencies: ['clients', 'lookups', 'currencies'] as const,
  workflows: ['clients', 'catalogue', 'workflows'] as const,
  workflowVersion: (definitionId: string, version: number) =>
    ['clients', 'catalogue', 'workflows', definitionId, version] as const,
  checkDefinitions: ['clients', 'catalogue', 'checks'] as const,
  checkPackages: ['clients', 'catalogue', 'packages'] as const,
};

/** FR-CL-01: the paged client list. `clients.read`. */
export function useClientList(params: ClientListParams) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.list(params),
    queryFn: async () => (await clientsApi.list(params)).data,
    enabled: can('clients.read'),
    staleTime: 30_000,
  });
}

/** FR-CL-03: one client master row. */
export function useClient(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.detail(clientId),
    queryFn: async () => (await clientsApi.get(clientId)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 30_000,
  });
}

/** FR-CL-04: the eight counters above the workspace. */
export function useClientCounters(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.counters(clientId),
    queryFn: async () => (await clientsApi.counters(clientId)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 30_000,
  });
}

/** FR-CL-10: the full configuration in one read, with its change timeline. */
export function useClientConfiguration(clientId: string, includeHistory = true) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.configuration(clientId, includeHistory),
    queryFn: async () => (await clientsApi.configuration(clientId, includeHistory)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/** FR-CL-07: the packages the client offers, each with its per-currency price list. */
export function useClientPackages(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.packages(clientId),
    queryFn: async () => (await clientsApi.packages(clientId)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/** FR-CL-09: personal-data fields; retired rows are an explicit include. */
export function useClientPersonalData(clientId: string, includeRetired = false) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.personalData(clientId, includeRetired),
    queryFn: async () => (await clientsApi.personalData(clientId, includeRetired)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/** FR-CL-06: the onboarding record — the ladder step and the configuration version beside it. */
export function useClientOnboarding(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.onboarding(clientId),
    queryFn: async () => (await clientsApi.onboarding(clientId)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/** FR-CL-17: the reviewer's screen. Gated on `clients.review` — the host refuses it otherwise. */
export function useClientReview(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.review(clientId),
    queryFn: async () => (await clientsApi.review(clientId)).data,
    enabled: Boolean(clientId) && can('clients.review'),
    staleTime: 15_000,
  });
}

/** The decision history (every action is immutable, so a short cache is safe). */
export function useClientOnboardingHistory(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.onboardingHistory(clientId),
    queryFn: async () => (await clientsApi.onboardingHistory(clientId)).data,
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/**
 * FR-CL-18: the live release and its immutable snapshot. Before the first publication the host
 * answers 409 `client_not_published`; that is the expected "not yet" state, not a failure, so the
 * query resolves `null` for it.
 */
export function useClientPublication(clientId: string) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.publication(clientId),
    queryFn: async () => {
      try {
        return (await clientsApi.publication(clientId)).data;
      } catch (error) {
        if (error instanceof ApiError && error.code === 'client_not_published') return null;
        throw error;
      }
    },
    enabled: Boolean(clientId) && can('clients.read'),
    staleTime: 15_000,
  });
}

/** FR-CL-11: the client's own audit trail — `clientaudit.read`, not `audit.read`. */
export function useClientAudit(clientId: string, params: AuditListParams = {}) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.audit(clientId, params),
    queryFn: async () => (await clientsApi.audit(clientId, params)).data,
    enabled: Boolean(clientId) && can('clientaudit.read'),
    staleTime: 15_000,
  });
}

/** The owner picker; `clients.kam`. */
export function useKamCandidates(params: { search?: string; includeInactive?: boolean } = {}) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...clientKeys.kam, params],
    queryFn: async () => (await clientsApi.keyAccountManagers({ ...params, pageSize: 100 })).data,
    enabled: can('clients.kam'),
    staleTime: 60_000,
  });
}

/** The reference masters the country picker reads (`lookups.read`). */
export function useCountries() {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.countries,
    queryFn: async () => (await catalogueApi.countries(false)).data,
    enabled: can('lookups.read'),
    staleTime: 5 * 60_000,
  });
}

/** Currency precision for the pricing grid (`lookups.read`). */
export function useCurrencies() {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.currencies,
    queryFn: async () => (await catalogueApi.currencies(false)).data,
    enabled: can('lookups.read'),
    staleTime: 5 * 60_000,
  });
}


/**
 * Every write answers the updated row, and every configuration write bumps `configurationVersion`
 * and may drop the ladder back to Draft — so a mutation refreshes the whole client subtree, and the
 * list (counters / status columns), never just the widget that fired it.
 */
function useInvalidateClient(clientId?: string) {
  const queryClient = useQueryClient();
  return () => {
    void queryClient.invalidateQueries({
      queryKey: clientId ? clientKeys.detail(clientId) : clientKeys.all,
    });
    void queryClient.invalidateQueries({ queryKey: ['clients', 'list'] });
  };
}

/** FR-CL-02: create the client master (`clients.write`). */
export function useCreateClient() {
  const invalidate = useInvalidateClient();
  return useMutation({
    mutationFn: async (body: CreateClientBody) => (await clientsApi.create(body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-03: edit the basic information (`clients.write`). */
export function useUpdateClient(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (body: UpdateClientBody) => (await clientsApi.update(clientId, body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-05: the country freezes its label from the master (`clients.write`). */
export function useSetClientCountry(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (countryCode: string | null) =>
      (await clientsApi.setCountry(clientId, countryCode)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-15: reactivate a deactivated client (`clients.deactivate`). */
export function useActivateClient(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async () => (await clientsApi.activate(clientId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-15: deactivate (`clients.deactivate`); the host also stops the in-flight cases. */
export function useDeactivateClient(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async () => (await clientsApi.deactivate(clientId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-16: move ownership between account managers (`clients.kam`). */
export function useAssignKam(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (kamAgentId: string | null) => (await clientsApi.assignKam(clientId, kamAgentId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-12: bind or migrate the workflow (`clients.caseflow`). */
export function useBindCaseflow(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { definitionId: string; version?: number }) =>
      (await clientsApi.bindCaseflow(clientId, input.definitionId, input.version)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-12: adopt a catalogue check (`checks.write`). */
export function useAdoptCheck(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { checkDefinitionId: string; version?: number }) =>
      (await clientsApi.adoptCheck(clientId, input.checkDefinitionId, input.version)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-12: retire a bound check (`checks.write`). */
export function useRetireCheck(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (checkCode: string) => (await clientsApi.retireCheck(clientId, checkCode)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-07: adopt a published catalogue package (`packages.write`). */
export function useAdoptPackage(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { packageDefinitionId: string; version?: number }) =>
      (await clientsApi.adoptPackage(clientId, input.packageDefinitionId, input.version)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-07: author a client-owned package (`packages.write`). */
export function useAuthorPackage(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (body: AuthorPackageBody) => (await clientsApi.authorPackage(clientId, body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-07: retire a package (`packages.write`). */
export function useRetirePackage(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (packageId: string) => (await clientsApi.retirePackage(clientId, packageId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-08: set one currency's amount on a package (`prices.write`). */
export function useSetPrice(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { packageId: string; currencyCode: string; body: SetPriceBody }) =>
      (await clientsApi.setPrice(clientId, input.packageId, input.currencyCode, input.body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-08: remove one currency from a package's price list (`prices.write`). */
export function useRemovePrice(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { packageId: string; currencyCode: string }) =>
      (await clientsApi.removePrice(clientId, input.packageId, input.currencyCode)).data,
    onSuccess: invalidate,
  });
}


/** FR-CL-09: add a personal-data field (`personaldata.write`). */
export function useAddPersonalData(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (body: AddPersonalDataBody) => (await clientsApi.addPersonalData(clientId, body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-09: edit a field — the host writes a new version (`personaldata.write`). */
export function useUpdatePersonalData(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (input: { fieldId: string; body: UpdatePersonalDataBody }) =>
      (await clientsApi.updatePersonalData(clientId, input.fieldId, input.body)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-09: retire a field (`personaldata.write`). */
export function useRetirePersonalData(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (fieldId: string) =>
      (await clientsApi.retirePersonalData(clientId, fieldId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-06: submit the draft for review (`clients.onboarding.submit`). */
export function useSubmitOnboarding(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async () => (await clientsApi.submitOnboarding(clientId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-17: approve the submitted configuration (`clients.review`). */
export function useApproveOnboarding(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async () => (await clientsApi.approveOnboarding(clientId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-17: reject with a reason — never free text (decision 9) (`clients.review`). */
export function useRejectOnboarding(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async (reason: string) => (await clientsApi.rejectOnboarding(clientId, reason)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-17: publish the approved version (`clients.publish`). */
export function usePublishOnboarding(clientId: string) {
  const invalidate = useInvalidateClient(clientId);
  return useMutation({
    mutationFn: async () => (await clientsApi.publishOnboarding(clientId)).data,
    onSuccess: invalidate,
  });
}

/** FR-CL-13: create a workflow draft header (`workflows.write`). */
export function useCreateWorkflowDefinition() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (body: { definitionId: string; workflowName: string; description?: string }) =>
      (await catalogueApi.createWorkflowDefinition(body)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: clientKeys.workflows }),
  });
}

/** FR-CL-13: append an immutable workflow version (`workflows.write`). */
export function usePublishWorkflowVersion() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (input: { definitionId: string; workflowJson: string }) =>
      (await catalogueApi.publishWorkflowVersion(input.definitionId, input.workflowJson)).data,
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: clientKeys.workflows }),
  });
}

/** FR-CL-13: the workflow lookup cards (`workflows.read`). */
export function useWorkflowDefinitions(params: { search?: string; status?: string } = {}) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...clientKeys.workflows, params],
    queryFn: async () => (await catalogueApi.workflowDefinitions({ ...params, pageSize: 100 })).data,
    enabled: can('workflows.read'),
    staleTime: 30_000,
  });
}

/** One published version body (kept for the composer / a later designer). */
export function useWorkflowVersion(definitionId: string, version: number) {
  const { can } = useAuth();
  return useQuery({
    queryKey: clientKeys.workflowVersion(definitionId, version),
    queryFn: async () => (await catalogueApi.workflowVersion(definitionId, version)).data,
    enabled: Boolean(definitionId) && version > 0 && can('workflows.read'),
    staleTime: 60_000,
  });
}

/** FR-CL-12: the check catalogue the wizard and the checks tab pick from (`checks.read`). */
export function useCheckDefinitions(params: { search?: string; status?: string } = {}) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...clientKeys.checkDefinitions, params],
    queryFn: async () => (await catalogueApi.checkDefinitions({ ...params, pageSize: 100 })).data,
    enabled: can('checks.read'),
    staleTime: 60_000,
  });
}

/** FR-CL-07: the package catalogue the adopt picker reads (`checks.read`). */
export function useCheckPackages(params: { search?: string; status?: string } = {}) {
  const { can } = useAuth();
  return useQuery({
    queryKey: [...clientKeys.checkPackages, params],
    queryFn: async () => (await catalogueApi.checkPackages({ ...params, pageSize: 100 })).data,
    enabled: can('checks.read'),
    staleTime: 60_000,
  });
}

/** FR-CL-08: a quote is a read-shaped POST — no cache to invalidate, the screen keeps the answer. */
export function useQuotePackage(clientId: string) {
  return useMutation({
    mutationFn: async (selectedOptionalChecks: string[]) =>
      (await clientsApi.quote(clientId, selectedOptionalChecks)).data,
  });
}


