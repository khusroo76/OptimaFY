import type { TFunction } from 'i18next';
import { ApiError } from '@/services/http';

/**
 * Turn a query failure into screen copy. A 403 becomes the shared "not available for your role"
 * line (the host stays the authority on permissions); anything else shows the server's own message
 * so the operator sees what actually failed instead of a generic apology.
 */
export function queryErrorText(error: unknown, t: TFunction): string {
  if (error instanceof ApiError) {
    return error.status === 403 ? t('common.notAvailableForRole') : error.message;
  }
  return t('common.unexpectedError');
}
