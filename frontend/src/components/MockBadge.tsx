import { Tag, Tooltip } from 'antd';
import { useTranslation } from 'react-i18next';

/**
 * The "Sample" chip (FR-X-08): every value that is not live data carries it, and names the backend
 * gap (`B3`, `B4`, …) that blocks the real source. There is no silent fallback to mock data.
 */
export function MockBadge({ gap }: { gap?: string }) {
  const { t } = useTranslation();
  const chip = <Tag color="gold">{t('common.sample')}</Tag>;

  return gap ? <Tooltip title={`Backend gap ${gap}`}>{chip}</Tooltip> : chip;
}
