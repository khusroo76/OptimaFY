import type { TFunction } from 'i18next';
import { ApiError } from '@/services/http';

/**
 * Turn a query failure into screen copy. A 403 becomes the shared "not available for your role"
 * line (the host stays the authority on permissions); a 5xx appends the server's correlation id so
 * the operator can quote it to the desk (FR-15); anything else shows the server's own message so
 * the screen states what actually failed instead of a generic apology.
 */
export function queryErrorText(error: unknown, t: TFunction): string {
  if (error instanceof ApiError) {
    if (error.status === 403) return t('common.notAvailableForRole');
    if (error.status >= 500 && error.correlationId) {
      return t('common.errorWithRef', { message: error.message, ref: error.correlationId });
    }
    return error.message;
  }
  return t('common.unexpectedError');
}
