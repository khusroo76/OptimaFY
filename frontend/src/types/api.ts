/** One v1 field error. `field` is the JSON name (`employeeCode`), not a C# property name. */
export interface V1Error {
  field: string | null;
  code: string;
  message: string;
}

/** The `/api/v1` envelope: `{success,message,data}` on success, `{success,message,errors[]}` on failure. */
export interface V1Envelope<T> {
  success: boolean;
  message: string;
  data?: T;
  errors?: V1Error[] | null;
}

/** Engine list endpoints answer a bare page (no envelope). */
export interface PagedResponse<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasNext: boolean;
}

/** Who the token was minted for; `data.user` of a sign-in response. */
export interface SignInUser {
  userId: string;
  userType: string;
  isSuperAdmin: boolean;
  employeeCode?: string | null;
  employeeName: string;
  roleCodes: string[];
  permissions: string[];
  orgUnitId?: string | null;
}

/**
 * The one-time challenge, present only when the host echoes it (`isDev: 1` + `AllowDevOtpResponse`).
 * `code` is typed for completeness and is NEVER rendered (FR-X-06).
 */
export interface IssuedOtp {
  challengeId: string;
  code?: string;
  expiresAt: string;
  expiresInSeconds: number;
}

export interface SignInResult {
  accessToken: string;
  tokenType: string;
  expiresAt: string;
  user: SignInUser;
  sessionId: string;
  refreshToken: string;
  refreshExpiresAt: string;
  otp?: IssuedOtp | null;
}

export interface PasswordPolicy {
  minLength: number;
  maxLength: number;
  requireUpper: boolean;
  requireLower: boolean;
  requireDigit: boolean;
  requireSpecial: boolean;
}

/**
 * The `/api/v1` page shape OptimumCore answers with: `data.items` + `data.pagination`
 * (`pageNumber`, not the engine's `page`). Kept separate from `PagedResponse<T>` on purpose.
 */
export interface V1Pagination {
  pageNumber: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface V1Page<T> {
  items: T[];
  pagination: V1Pagination;
}

/** `GET /api/v1/core/reports/onboarding` — the whole client pipeline in one read (FR-DA-01..13). */
export interface OnboardingReport {
  draft: number;
  submitted: number;
  rejected: number;
  approved: number;
  published: number;
  total: number;
  awaitingReview: number;
  liveWithUnpublishedChanges: number;
  activePackages: number;
  pricedCurrencies: number;
}

/** One row of `GET /api/v1/core/clients` (B4: the row carries no `onboardingStatus` / `nextAction`). */
export interface ClientListRow {
  id: string;
  clientCode: string;
  clientNameEn: string;
  clientNameAr?: string | null;
  status: string;
  kamAgentId?: string | null;
  kamName?: string | null;
  checkCount?: number | null;
  countryCode?: string | null;
  ready?: boolean | null;
  createdAt?: string | null;
  updatedAt?: string | null;
  deactivatedAt?: string | null;
}

/** One row of `GET /api/v1/core/audit` (FR-DA-11). */
export interface AuditEntry {
  id: string;
  occurredAt: string;
  actorId?: string | null;
  actorName?: string | null;
  action: string;
  entityType?: string | null;
  entityId?: string | null;
  summary?: string | null;
}

/** One row of `GET /api/v1/core/users`. `openCaseload` is the server's assignment weight (FR-DO-10). */
export interface StaffListRow {
  userId: string;
  employeeCode?: string | null;
  employeeName: string;
  email?: string | null;
  roleCodes: string[];
  status?: string | null;
  openCaseload?: number | null;
}

/* ------------------------------------------------------------------ *
 * Wave 3 — client management, onboarding and the design catalogues.
 * Every shape below mirrors an OptimumCore v1 record
 * (`src/OptimaFY.OptimumCore/Application/{Clients,Definitions,Lookups}`).
 * ------------------------------------------------------------------ */

/** The workflow binding as a client row carries it. */
export interface CaseflowSummary {
  definitionId: string;
  version: number;
  description: string;
  effectiveFrom: string;
  updateAvailable: boolean;
}

/** `ClientResponse` — the full client master row (`GET /api/v1/core/clients/{id}`). */
export interface ClientRecord {
  id: string;
  clientCode: string;
  clientNameEn: string;
  clientNameAr?: string | null;
  clientAddressEn?: string | null;
  clientAddressAr?: string | null;
  kamAgentId?: string | null;
  kamName?: string | null;
  status: string;
  checkCount: number;
  caseflow?: CaseflowSummary | null;
  createdAt: string;
  updatedAt?: string | null;
  deactivatedAt?: string | null;
  ready: boolean;
  missing?: string[] | null;
  countryCode?: string | null;
  countrySnapshotJson?: string | null;
  paymentType?: string | null;
  enableBusinessPartners?: boolean;
  autoApproveBusinessPartners?: boolean;
  aliasName?: string | null;
  urlName?: string | null;
  serviceProvider?: string | null;
  serviceType?: string | null;
  paymentGateway?: string | null;
  smsGateway?: string | null;
  authenticationMethod?: string | null;
  enableReferenceBasedRegistration?: boolean;
  enableFeedback?: boolean;
  descriptionEn?: string | null;
  descriptionAr?: string | null;
  baseUrl?: string | null;
  homePageUrl?: string | null;
  supportUrl?: string | null;
  aboutUsUrl?: string | null;
  privacyPolicyUrl?: string | null;
  termsOfUseUrl?: string | null;
  pricingUrl?: string | null;
  youtubeUrl?: string | null;
}

/** A candidate owner (`GET /api/v1/core/key-account-managers`, `clients.kam`). */
export interface KamCandidate {
  agentId: string;
  employeeCode: string;
  fullName: string;
  email: string;
  assignedClients: number;
  isActive: boolean;
}

/** One of the eight counters above the client screen (`GET …/clients/{id}/counters`). */
export interface ClientCounters {
  forms: number;
  applications: number;
  applicationsInProgress: number;
  businessPartners: number;
  clientUsers: number;
  referenceCodes: number;
  feedback: number;
  lastReferenceCodeUsedAt?: string | null;
}

/** The client's active workflow copy (`GET …/configuration` → `caseflow`). */
export interface ClientCaseflow {
  id: string;
  definitionId: string;
  version: number;
  latestVersion: number;
  updateAvailable: boolean;
  description: string;
  status: string;
  effectiveFrom: string;
  createdBy: string;
  workflowJson: string;
}

/** The client's frozen copy of one check (`GET …/configuration` → `checks[]`). */
export interface ClientCheck {
  id: string;
  checkCode: string;
  checkNameEn: string;
  checkNameAr?: string | null;
  family: string;
  version: number;
  latestVersion: number;
  updateAvailable: boolean;
  status: string;
  definitionJson: string;
  createdAt: string;
}

/** A member check inside a client package copy. */
export interface ClientPackageMember {
  checkCode: string;
  isOptional: boolean;
  unitCost?: number | null;
}

/** The client's active package copy (`GET …/configuration` → `package`). */
export interface ClientPackageCopy {
  id: string;
  packageCode: string;
  packageNameEn: string;
  packageNameAr?: string | null;
  version: number;
  latestVersion: number;
  updateAvailable: boolean;
  price: number;
  currency: string;
  status: string;
  checks: ClientPackageMember[];
  definitionJson: string;
  createdAt: string;
}

/** One line of the change timeline. */
export interface ConfigurationHistoryEntry {
  id: string;
  configurationType: string;
  referenceCode: string;
  fromVersion: number;
  toVersion: number;
  changeType: string;
  changedAt: string;
  changedBy: string;
}

/** One response for the whole configuration screen. */
export interface ClientConfiguration {
  client: ClientRecord;
  caseflow?: ClientCaseflow | null;
  package?: ClientPackageCopy | null;
  checks: ClientCheck[];
  history: ConfigurationHistoryEntry[];
}

/** Case stages, exactly as `CaseStage` is serialised by CaseEngine. */
export type CaseStage =
  | 'Submitted'
  | 'InProgress'
  | 'Pending'
  | 'UnderReview'
  | 'Sufficient'
  | 'Finalised'
  | 'HandedToQa'
  | 'Cancelled';

/** One row of `GET /api/cases` (bare engine page, no envelope). */
export interface CaseListRow {
  id: string;
  referenceNumber: string;
  applicantName?: string | null;
  stage: CaseStage | string;
  status: string;
  portalStatus?: string | null;
  ownerAgentId?: string | null;
  submittedAt?: string | null;
  lastTransitionAt?: string | null;
  submittedByCorporateId?: string | null;
  submittedByUserName?: string | null;
}

/** The engine page: `page`, not `pageNumber`, and no `hasNext`. */
export interface EnginePage<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export type SlaBand = 'Green' | 'Amber' | 'Red' | 'Purple' | 'Black';

/** One row of `GET /api/insufficiencies` — the IMT worklist grid row with its live clock. */
export interface InsufficiencyListRow {
  id: string;
  caseId?: string | null;
  referenceNumber?: string | null;
  applicantName?: string | null;
  type?: string | null;
  reason?: string | null;
  status: string;
  isOpen: boolean;
  band: SlaBand | string;
  clockState?: string | null;
  elapsedWorkingDays?: number | null;
  remainingWorkingDays?: number | null;
  percentUsed?: number | null;
  windowExpired?: boolean | null;
  raisedAt?: string | null;
  windowEndsAt?: string | null;
  resolvedAt?: string | null;
  evidenceCount?: number | null;
  assignedTo?: string | null;
}

/** The `totals` block of a `GET /api/insufficiencies` page: zero-filled for the filtered set. */
export interface InsufficiencyTotals {
  total: number;
  open: number;
  expired: number;
  unassigned: number;
  marked: number;
  byBand: Partial<Record<SlaBand, number>>;
  byStatus: Record<string, number>;
}

/** One amount of a client package in one currency (`GET …/packages`). */
export interface ClientPackagePrice {
  currencyCode: string;
  amount: number;
  isPriceInclusiveWithTax: boolean;
  decimalPlaces: number;
  updatedAt: string;
}

/** One package the client offers (`GET …/packages`). */
export interface ClientPackageDetail {
  id: string;
  packageCode: string;
  packageNameEn: string;
  packageNameAr?: string | null;
  version: number;
  origin: string;
  status: string;
  price: number;
  currency: string;
  isPriceInclusiveWithTax: boolean;
  checkCodes: string[];
  prices: ClientPackagePrice[];
  createdAt: string;
  updatedAt?: string | null;
}

/** One line of a package quote. */
export interface PackageQuoteLine {
  checkCode: string;
  family: string;
  isOptional: boolean;
  unitCost?: number | null;
  selected: boolean;
}

/** `POST …/packages/quote` — the offered price plus the optional members chosen. */
export interface PackageQuote {
  packageCode: string;
  version: number;
  packagePrice: number;
  currency: string;
  lines: PackageQuoteLine[];
  total: number;
}

/** The onboarding record (`GET …/clients/{id}/onboarding`), answered by every write too. */
export interface ClientOnboarding {
  clientId: string;
  clientCode: string;
  onboardingStatus: string;
  configurationVersion: number;
  publishedVersion: number;
  submittedAt?: string | null;
  approvedAt?: string | null;
  rejectedAt?: string | null;
  rejectionReason?: string | null;
  publishedAt?: string | null;
  hasUnpublishedChanges: boolean;
}

/** One immutable decision on the record (`GET …/onboarding/history`). */
export interface ClientApproval {
  id: string;
  action: string;
  configurationVersion: number;
  reason?: string | null;
  actorName: string;
  occurredAt: string;
}

/** The live release (`GET …/onboarding/publication`; 409 `client_not_published` before the first). */
export interface ClientPublication {
  clientId: string;
  clientCode: string;
  publicationNumber: number;
  configurationVersion: number;
  fingerprint: string;
  publishedBy: string;
  publishedAt: string;
  snapshotJson: string;
}

export interface ReviewCheckItem {
  checkCode: string;
  checkNameEn: string;
  family: string;
  version: number;
  origin: string;
}

export interface ReviewPriceItem {
  currencyCode: string;
  amount: number;
  isPriceInclusiveWithTax: boolean;
  decimalPlaces: number;
}

export interface ReviewPackageItem {
  packageId: string;
  packageCode: string;
  packageNameEn: string;
  version: number;
  origin: string;
  prices: ReviewPriceItem[];
}

export interface ReviewPersonalDataItem {
  fieldCode: string;
  labelEn: string;
  fieldType: string;
  version: number;
  isRequired: boolean;
}

/** The reviewer's screen (`GET …/onboarding/review`, `clients.review`). */
export interface ClientReview {
  onboarding: ClientOnboarding;
  countryCode?: string | null;
  countryName?: string | null;
  caseflowDefinitionId?: string | null;
  caseflowVersion?: number | null;
  checks: ReviewCheckItem[];
  packages: ReviewPackageItem[];
  personalDataFields: ReviewPersonalDataItem[];
  blockingIssues: string[];
  history: ClientApproval[];
}

/** One line of the client's own audit trail (`GET …/clients/{id}/audit`, `clientaudit.read`). */
export interface ClientAuditEntry {
  id: string;
  action: string;
  entityType: string;
  entityId?: string | null;
  entityLabel?: string | null;
  configurationVersion: number;
  summary: string;
  detailJson?: string | null;
  actorName: string;
  occurredAt: string;
}

/** One personal-data field pinned to this client's cases. */
export interface ClientPersonalDataField {
  id: string;
  fieldCode: string;
  labelEn: string;
  labelAr?: string | null;
  fieldType: string;
  isRequired: boolean;
  version: number;
  displayOrder: number;
  status: string;
  createdAt: string;
  updatedAt?: string | null;
}

export interface InsufficiencyPage extends EnginePage<InsufficiencyListRow> {
  hasMore?: boolean;
  unpaged?: boolean;
  truncated?: boolean;
  totals: InsufficiencyTotals;
}

/* ------------------------------------------------------------------ *
 * Wave 3 — the global design catalogues and the reference masters.
 * ------------------------------------------------------------------ */

/** One workflow version in the catalogue (`GET /api/v1/core/workflow-definitions`). */
export interface WorkflowVersionSummary {
  version: number;
  fingerprint: string;
  activityCount: number;
  publishedAt: string;
  publishedBy: string;
}

/** One workflow design in the global catalogue — the lookup card. */
export interface WorkflowDefinition {
  definitionId: string;
  workflowName: string;
  description: string;
  status: string;
  currentVersion: number;
  versions: WorkflowVersionSummary[];
  createdAt: string;
  updatedAt?: string | null;
  publishedAt?: string | null;
}

/** One published version body (`GET …/workflow-definitions/{id}/versions/{version}`). */
export interface WorkflowVersionDetail {
  definitionId: string;
  version: number;
  fingerprint: string;
  activityCount: number;
  workflowJson: string;
  publishedAt: string;
  publishedBy: string;
}

/** A check in the global catalogue — the check picker row. */
export interface CheckDefinitionRow {
  id: string;
  checkCode: string;
  checkNameEn: string;
  checkNameAr?: string | null;
  family: string;
  status: string;
  currentVersion: number;
}

/** A package in the global catalogue — the adopt picker row. */
export interface CheckPackageRow {
  id: string;
  packageCode: string;
  packageNameEn: string;
  packageNameAr?: string | null;
  descriptionEn: string;
  status: string;
  currentVersion: number;
  currentPrice: number;
  currentCurrency: string;
  currentCheckCount: number;
}

/** A country in the reference master (`lookups.read`). */
export interface CountryLookup {
  code: string;
  nameEn: string;
  nameAr?: string | null;
  phoneCode?: string | null;
  isActive: boolean;
}

/** A currency in the reference master, with the precision its amounts render at. */
export interface CurrencyLookup {
  code: string;
  nameEn: string;
  nameAr?: string | null;
  symbol?: string | null;
  decimalPlaces: number;
  isActive: boolean;
}
