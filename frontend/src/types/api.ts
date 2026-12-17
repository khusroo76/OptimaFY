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
