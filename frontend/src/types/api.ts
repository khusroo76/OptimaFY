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

export interface InsufficiencyPage extends EnginePage<InsufficiencyListRow> {
  hasMore?: boolean;
  unpaged?: boolean;
  truncated?: boolean;
  totals: InsufficiencyTotals;
}
