import { Alert, Button } from 'antd';
import { useTranslation } from 'react-i18next';

/** Inline failure banner with an optional retry (FR-X-07). Never a toast-only failure. */
export function ErrorState({ message, onRetry }: { message: string; onRetry?: () => void }) {
  const { t } = useTranslation();

  return (
    <Alert
      type="error"
      showIcon
      message={message}
      style={{ marginBottom: 'var(--of-space-lg)' }}
      action={
        onRetry ? (
          <Button size="small" onClick={onRetry}>
            {t('common.retry')}
          </Button>
        ) : undefined
      }
    />
  );
}
