import axios, { AxiosHeaders, type AxiosError, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import type { SignInResult, V1Envelope, V1Error } from '@/types/api';
import { clearSession, loadSession, saveSession, sessionFromSignIn, type Session } from '@/services/session';

/**
 * The one failure type every screen sees. `code` is the server's error code
 * (`invalid_credentials`, `account_locked`, `otp_expired`, …) or a client code
 * (`network_error`, `unexpected_response`, `http_<status>`).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly errors: V1Error[];
  readonly correlationId?: string;

  constructor(status: number, code: string, message: string, errors: V1Error[] = [], correlationId?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.errors = errors;
    this.correlationId = correlationId;
  }

  fieldError(field: string): string | undefined {
    return this.errors.find((error) => error.field === field)?.message;
  }

  fieldCode(field: string): string | undefined {
    return this.errors.find((error) => error.field === field)?.code;
  }
}

type RetriableConfig = InternalAxiosRequestConfig & { _retried?: boolean };

const AUTH_ROUTES = [
  '/api/v1/core/auth/login',
  '/api/v1/core/auth/verify-otp',
  '/api/v1/core/auth/refresh',
  '/api/v1/core/auth/logout',
];

function isAuthRoute(url?: string): boolean {
  return !!url && AUTH_ROUTES.some((route) => url.includes(route));
}

function newCorrelationId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `web-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

/** Unwrap a V1 envelope or throw the matching `ApiError` (exported for tests). */
export function unwrapEnvelope<T>(
  status: number,
  body: V1Envelope<T> | null | undefined,
): { data: T; message: string } {
  if (!body || typeof body !== 'object') {
    throw new ApiError(status, 'unexpected_response', 'The server returned an unexpected response.');
  }

  if (body.success !== true) {
    const first = body.errors?.[0];
    throw new ApiError(
      status,
      first?.code ?? 'request_failed',
      body.message || first?.message || 'The request failed.',
      body.errors ?? [],
    );
  }

  return { data: body.data as T, message: body.message };
}

/** Normalise anything thrown by axios into an `ApiError` (exported for tests). */
export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) return error;

  if (axios.isAxiosError(error)) {
    const response = error.response;
    if (!response) {
      return new ApiError(0, 'network_error', error.message || 'Network error');
    }

    const body = response.data as { message?: string; errors?: V1Error[] } | undefined;
    const errors = Array.isArray(body?.errors) ? body.errors : [];
    const first = errors[0];
    const correlation = response.headers?.['x-correlation-id'];

    return new ApiError(
      response.status,
      first?.code ?? `http_${response.status}`,
      body?.message || first?.message || error.message,
      errors,
      typeof correlation === 'string' ? correlation : undefined,
    );
  }

  if (error instanceof Error) return new ApiError(0, 'unknown_error', error.message);
  return new ApiError(0, 'unknown_error', 'Unknown error');
}

let onUnauthorized: (() => void) | null = null;

/** AuthProvider registers this to drop its in-memory session when a refresh fails. */
export function setUnauthorizedHandler(handler: (() => void) | null): void {
  onUnauthorized = handler;
}

let refreshInFlight: Promise<Session> | null = null;

/**
 * Rotate the refresh pair through `POST /api/v1/core/auth/refresh`. Single-flight: concurrent
 * 401s share one call so a rotating token is never redeemed twice.
 */
export function refreshSession(): Promise<Session> {
  const current = loadSession();
  if (!current?.refreshToken) {
    return Promise.reject(new ApiError(401, 'refresh_token_invalid', 'Your session has ended. Sign in again.'));
  }

  refreshInFlight ??= axios
    .post<V1Envelope<SignInResult>>('/api/v1/core/auth/refresh', { refreshToken: current.refreshToken })
    .then((response) => {
      const { data } = unwrapEnvelope(response.status, response.data);
      const next = sessionFromSignIn(data, current.remember);
      saveSession(next);
      return next;
    })
    .finally(() => {
      refreshInFlight = null;
    });

  return refreshInFlight;
}

export const api = axios.create({
  headers: { 'Content-Type': 'application/json' },
  timeout: 30_000,
});

api.interceptors.request.use((config) => {
  const headers = AxiosHeaders.from(config.headers);
  headers.set('X-Correlation-Id', newCorrelationId());

  const session = loadSession();
  if (session?.accessToken) {
    headers.set('Authorization', `Bearer ${session.accessToken}`);
  }

  config.headers = headers;
  return config;
});

api.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const config = error.config as RetriableConfig | undefined;
    const status = error.response?.status;

    if (status === 401 && config && !config._retried && !isAuthRoute(config.url)) {
      config._retried = true;
      try {
        const refreshed = await refreshSession();
        const headers = AxiosHeaders.from(config.headers);
        headers.set('Authorization', `Bearer ${refreshed.accessToken}`);
        config.headers = headers;
        return await api.request(config);
      } catch {
        clearSession();
        onUnauthorized?.();
      }
    }

    return Promise.reject(toApiError(error));
  },
);

/** Run a `/api/v1` request and return the unwrapped `data` plus the envelope message. */
export async function v1Request<T>(
  request: Promise<AxiosResponse<V1Envelope<T>>>,
): Promise<{ data: T; message: string }> {
  try {
    const response = await request;
    return unwrapEnvelope(response.status, response.data);
  } catch (error) {
    throw toApiError(error);
  }
}
