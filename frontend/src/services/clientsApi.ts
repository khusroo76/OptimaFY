import type { AuditListParams, ClientListParams } from '@/services/coreApi';
import { api, v1Request } from '@/services/http';
import type {
  ClientApproval,
  ClientAuditEntry,
  ClientCaseflow,
  ClientCheck,
  ClientConfiguration,
  ClientCounters,
  ClientOnboarding,
  ClientPackageDetail,
  ClientPersonalDataField,
  ClientPublication,
  ClientRecord,
  ClientReview,
  KamCandidate,
  PackageQuote,
  V1Page,
} from '@/types/api';

/** `POST /api/v1/core/clients` — the client master's create body. */
export interface CreateClientBody {
  clientCode: string;
  clientNameEn: string;
  clientAddressEn: string;
  kamAgentId?: string | null;
  clientNameAr?: string | null;
  clientAddressAr?: string | null;
}

/** `PUT /api/v1/core/clients/{clientId}` — omitted members keep their value. */
export interface UpdateClientBody {
  clientNameEn?: string;
  clientAddressEn?: string;
  clientNameAr?: string | null;
  clientAddressAr?: string | null;
}

/** `POST /api/v1/core/clients/{clientId}/personal-data`. */
export interface AddPersonalDataBody {
  fieldCode: string;
  labelEn: string;
  fieldType?: string;
  isRequired?: boolean;
  labelAr?: string | null;
  displayOrder?: number;
}

/** `PUT /api/v1/core/clients/{clientId}/personal-data/{fieldId}` — the edit is a new version. */
export interface UpdatePersonalDataBody {
  labelEn: string;
  fieldType?: string;
  isRequired?: boolean;
  labelAr?: string | null;
  displayOrder?: number;
}

/** One price to set on a client package (`PUT …/prices/{currencyCode}`). */
export interface SetPriceBody {
  amount: number;
  isPriceInclusiveWithTax?: boolean;
}

/** One currency amount inside `POST /clients/{id}/packages`. */
export interface AuthorPackagePriceBody {
  currencyCode: string;
  amount: number;
  isPriceInclusiveWithTax?: boolean;
}

/** `POST /api/v1/core/clients/{clientId}/packages` — an authored, client-owned package. */
export interface AuthorPackageBody {
  packageCode: string;
  packageNameEn: string;
  checkCodes: string[];
  prices: AuthorPackagePriceBody[];
  packageNameAr?: string | null;
  descriptionEn?: string | null;
  descriptionAr?: string | null;
  isPriceInclusiveWithTax?: boolean;
}

/**
 * The client management surface of OptimumCore (FR-CL-01 … FR-CL-18). Every call resolves through
 * `v1Request`, so a failure arrives as `ApiError` carrying the server's field errors and message.
 */
export const clientsApi = {
  /** FR-CL-01 — the paged client list. `onboardingStatus` is not bound by the host (gap B4). */
  list: (params: ClientListParams = {}) =>
    v1Request<V1Page<ClientRecord>>(api.get('/api/v1/core/clients', { params })),

  get: (clientId: string) => v1Request<ClientRecord>(api.get(`/api/v1/core/clients/${clientId}`)),

  create: (body: CreateClientBody) => v1Request<ClientRecord>(api.post('/api/v1/core/clients', body)),

  update: (clientId: string, body: UpdateClientBody) =>
    v1Request<ClientRecord>(api.put(`/api/v1/core/clients/${clientId}`, body)),

  setCountry: (clientId: string, countryCode: string | null) =>
    v1Request<ClientRecord>(api.put(`/api/v1/core/clients/${clientId}/country`, { countryCode })),

  activate: (clientId: string) => v1Request<ClientRecord>(api.patch(`/api/v1/core/clients/${clientId}/activate`)),

  deactivate: (clientId: string) =>
    v1Request<ClientRecord>(api.patch(`/api/v1/core/clients/${clientId}/deactivate`)),

  assignKam: (clientId: string, kamAgentId: string | null) =>
    v1Request<ClientRecord>(
      api.put(`/api/v1/core/clients/${clientId}/key-account-manager`, { kamAgentId }),
    ),

  counters: (clientId: string) =>
    v1Request<ClientCounters>(api.get(`/api/v1/core/clients/${clientId}/counters`)),

  /** FR-CL-10 — the whole configuration in one read; `updateAvailable` is computed per read. */
  configuration: (clientId: string, includeHistory = false) =>
    v1Request<ClientConfiguration>(
      api.get(`/api/v1/core/clients/${clientId}/configuration`, { params: { includeHistory } }),
    ),

  /** Bind (or migrate) the client to a published workflow definition (`clients.caseflow`). */
  bindCaseflow: (clientId: string, definitionId: string, version?: number) =>
    v1Request<ClientCaseflow>(
      api.put(`/api/v1/core/clients/${clientId}/caseflow`, { definitionId, version: version ?? null }),
    ),

  /** Adopt a catalogue check (`checks.write`). */
  adoptCheck: (clientId: string, checkDefinitionId: string, version?: number) =>
    v1Request<ClientCheck>(
      api.post(`/api/v1/core/clients/${clientId}/checks`, {
        checkDefinitionId,
        version: version ?? null,
      }),
    ),

  retireCheck: (clientId: string, checkCode: string) =>
    v1Request<{ checkCode: string; status: string }>(
      api.delete(`/api/v1/core/clients/${clientId}/checks/${encodeURIComponent(checkCode)}`),
    ),

  /** FR-CL-07 — the packages the client offers. */
  packages: (clientId: string) =>
    v1Request<ClientPackageDetail[]>(api.get(`/api/v1/core/clients/${clientId}/packages`)),

  adoptPackage: (clientId: string, packageDefinitionId: string, version?: number) =>
    v1Request<ClientPackageDetail>(
      api.post(`/api/v1/core/clients/${clientId}/packages/adopt`, {
        packageDefinitionId,
        version: version ?? null,
      }),
    ),

  /** Author a client-owned package (`packages.write`). */
  authorPackage: (clientId: string, body: AuthorPackageBody) =>
    v1Request<ClientPackageDetail>(api.post(`/api/v1/core/clients/${clientId}/packages`, body)),

  retirePackage: (clientId: string, packageId: string) =>
    v1Request<{ packageId: string; status: string }>(
      api.delete(`/api/v1/core/clients/${clientId}/packages/${packageId}`),
    ),

  /** FR-CL-08 — set one currency's amount on a package (`prices.write`). */
  setPrice: (clientId: string, packageId: string, currencyCode: string, body: SetPriceBody) =>
    v1Request<ClientPackageDetail>(
      api.put(`/api/v1/core/clients/${clientId}/packages/${packageId}/prices/${currencyCode}`, body),
    ),

  removePrice: (clientId: string, packageId: string, currencyCode: string) =>
    v1Request<ClientPackageDetail>(
      api.delete(`/api/v1/core/clients/${clientId}/packages/${packageId}/prices/${currencyCode}`),
    ),

  quote: (clientId: string, selectedOptionalChecks: string[] = []) =>
    v1Request<PackageQuote>(
      api.post(`/api/v1/core/clients/${clientId}/packages/quote`, { selectedOptionalChecks }),
    ),

  /** FR-CL-09 — personal-data fields; retired rows need `includeRetired`. */
  personalData: (clientId: string, includeRetired = false) =>
    v1Request<ClientPersonalDataField[]>(
      api.get(`/api/v1/core/clients/${clientId}/personal-data`, { params: { includeRetired } }),
    ),

  addPersonalData: (clientId: string, body: AddPersonalDataBody) =>
    v1Request<ClientPersonalDataField>(
      api.post(`/api/v1/core/clients/${clientId}/personal-data`, body),
    ),

  updatePersonalData: (clientId: string, fieldId: string, body: UpdatePersonalDataBody) =>
    v1Request<ClientPersonalDataField>(
      api.put(`/api/v1/core/clients/${clientId}/personal-data/${fieldId}`, body),
    ),

  retirePersonalData: (clientId: string, fieldId: string) =>
    v1Request<{ fieldId: string; status: string }>(
      api.delete(`/api/v1/core/clients/${clientId}/personal-data/${fieldId}`),
    ),

  /** FR-CL-06 / FR-CL-17 — the onboarding record and its ladder. */
  onboarding: (clientId: string) =>
    v1Request<ClientOnboarding>(api.get(`/api/v1/core/clients/${clientId}/onboarding`)),

  submitOnboarding: (clientId: string) =>
    v1Request<ClientOnboarding>(api.post(`/api/v1/core/clients/${clientId}/onboarding/submit`)),

  approveOnboarding: (clientId: string) =>
    v1Request<ClientOnboarding>(api.post(`/api/v1/core/clients/${clientId}/onboarding/approve`)),

  rejectOnboarding: (clientId: string, reason: string) =>
    v1Request<ClientOnboarding>(
      api.post(`/api/v1/core/clients/${clientId}/onboarding/reject`, { reason }),
    ),

  publishOnboarding: (clientId: string) =>
    v1Request<ClientOnboarding>(api.post(`/api/v1/core/clients/${clientId}/onboarding/publish`)),

  review: (clientId: string) =>
    v1Request<ClientReview>(api.get(`/api/v1/core/clients/${clientId}/onboarding/review`)),

  onboardingHistory: (clientId: string) =>
    v1Request<ClientApproval[]>(api.get(`/api/v1/core/clients/${clientId}/onboarding/history`)),

  /** 409 `client_not_published` before the first release — the screen reads that as "not yet". */
  publication: (clientId: string) =>
    v1Request<ClientPublication>(
      api.get(`/api/v1/core/clients/${clientId}/onboarding/publication`),
    ),

  /** FR-CL-11 — the client's own audit trail (`clientaudit.read`). */
  audit: (clientId: string, params: AuditListParams = {}) =>
    v1Request<V1Page<ClientAuditEntry>>(
      api.get(`/api/v1/core/clients/${clientId}/audit`, { params }),
    ),

  /** The owner picker; the host requires `clients.kam`. */
  keyAccountManagers: (
    params: { search?: string; includeInactive?: boolean; pageNumber?: number; pageSize?: number } = {},
  ) =>
    v1Request<V1Page<KamCandidate>>(
      api.get('/api/v1/core/key-account-managers', { params }),
    ),
};
