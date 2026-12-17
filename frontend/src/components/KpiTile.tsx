import { Button, Card, Skeleton, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { MockBadge } from '@/components/MockBadge';

interface KpiTileProps {
  label: string;
  /** Omit while the query is pending; pass the number once it lands. Anything empty renders `—`. */
  value?: number | string | null;
  loading?: boolean;
  /** Localised failure copy; it replaces the value and never falls back to a mock number. */
  error?: string;
  /** One supporting line under the value (formula, scope, or the backend gap behind it). */
  hint?: string;
  /** Backend gap that blocks the live source: renders the Sample chip and names the gap. */
  gap?: string;
  onRetry?: () => void;
}

/**
 * The shared dashboard tile (FR-DA-01 … FR-DO-12). Exposes `role="group"` + `aria-label` so a test
 * or screen reader can address one tile while several sit on the same row.
 */
export function KpiTile({ label, value, loading, error, hint, gap, onRetry }: KpiTileProps) {
  const { t } = useTranslation();
  const shown = value === null || value === undefined || value === '' ? '—' : value;

  return (
    <Card size="small" role="group" aria-label={label} style={{ height: '100%' }}>
      <div
        style={{
          display: 'flex',
          alignItems: 'flex-start',
          justifyContent: 'space-between',
          gap: 'var(--of-space-xs)',
        }}
      >
        <Typography.Text type="secondary" style={{ fontSize: 13 }}>
          {label}
        </Typography.Text>
        {gap ? <MockBadge gap={gap} /> : null}
      </div>

      {loading ? (
        <Skeleton.Input active size="small" style={{ width: 56, marginTop: 8 }} />
      ) : error ? (
        <Typography.Text type="danger" style={{ display: 'block', marginTop: 4, fontSize: 13 }}>
          {error}
          {onRetry ? (
            <Button type="link" size="small" onClick={onRetry} style={{ paddingInline: 4 }}>
              {t('common.retry')}
            </Button>
          ) : null}
        </Typography.Text>
      ) : (
        <div
          style={{
            fontSize: 26,
            fontWeight: 600,
            lineHeight: 1.2,
            marginTop: 2,
            fontVariantNumeric: 'tabular-nums',
          }}
        >
          {shown}
        </div>
      )}

      {hint ? (
        <Typography.Paragraph type="secondary" style={{ fontSize: 12, margin: '4px 0 0' }}>
          {hint}
        </Typography.Paragraph>
      ) : null}
    </Card>
  );
}
