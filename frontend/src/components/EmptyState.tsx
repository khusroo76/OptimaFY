import { Empty } from 'antd';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

/** Shared empty state for tables and cards (FR-13): one illustration, one honest line of copy. */
export function EmptyState({ description, compact = true }: { description?: ReactNode; compact?: boolean }) {
  const { t } = useTranslation();

  return (
    <Empty
      image={compact ? Empty.PRESENTED_IMAGE_SIMPLE : undefined}
      description={description ?? t('common.noData')}
    />
  );
}
