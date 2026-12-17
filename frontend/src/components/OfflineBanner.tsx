import { Alert } from 'antd';
import { useTranslation } from 'react-i18next';
import { useOnline } from '@/app/useOnline';

/** FR-15: one banner for the whole app while the browser reports no connection. */
export function OfflineBanner() {
  const { t } = useTranslation();
  const online = useOnline();

  if (online) return null;

  return <Alert banner type="warning" showIcon message={t('shell.offline')} />;
}
