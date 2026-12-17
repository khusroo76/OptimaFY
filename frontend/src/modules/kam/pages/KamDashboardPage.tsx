import { Card, Col, Row, Space, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { GapTag } from '@/components/GapTag';
import { KpiTile } from '@/components/KpiTile';
import { PageHeader } from '@/components/PageHeader';
import { queryErrorText } from '@/components/queryHelpers';
import { useOnboardingReport } from '@/modules/dashboard/hooks';

/**
 * `/kam` — the key account manager board (FR-DK-01 … FR-DK-08). The onboarding report is the only
 * live read the host offers a KAM today: it is organisation-wide, so each count carries a `B3` tag
 * naming the per-KAM scoping gap. The review queue and the "by me" trail have no endpoint at all,
 * so those cards state the gap instead of rendering invented rows.
 */
export function KamDashboardPage() {
  const { t } = useTranslation();
  const report = useOnboardingReport();

  const canReadReport = useCan('clients.reports.read');
  const data = report.data;
  const loading = canReadReport && report.isPending;
  const error = !canReadReport
    ? t('common.notAvailableForRole')
    : report.isError
      ? queryErrorText(report.error, t)
      : undefined;
  const retry = () => {
    void report.refetch();
  };

  const tiles = [
    {
      key: 'review',
      label: t('dashboard.kam.awaitingMyReview'),
      value: data?.awaitingReview,
      hint: t('dashboard.kam.awaitingMyReviewHint'),
    },
    {
      key: 'config',
      label: t('dashboard.kam.configPending'),
      value: data?.liveWithUnpublishedChanges,
      hint: t('dashboard.kam.configPendingHint'),
    },
    {
      key: 'packages',
      label: t('dashboard.kam.packagesIncomplete'),
      hint: t('dashboard.kam.packagesIncompleteHint'),
    },
    {
      key: 'pricing',
      label: t('dashboard.kam.pricingIncomplete'),
      hint: t('dashboard.kam.pricingIncompleteHint'),
    },
    {
      key: 'ready',
      label: t('dashboard.kam.readyForPublication'),
      hint: t('dashboard.kam.readyForPublicationHint'),
    },
    {
      key: 'published',
      label: t('dashboard.kam.publishedClients'),
      value: data?.published,
      hint: t('dashboard.kam.publishedClientsHint'),
    },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <PageHeader
        title={t('dashboard.kam.title')}
        subtitle={t('dashboard.kam.subtitle')}
        note={
          <>
            {t('dashboard.kam.orgScope', { gap: 'B3' })} <GapTag gap="B3" />
          </>
        }
      />

      <Row gutter={[16, 16]}>
        {tiles.map((tile) => (
          <Col key={tile.key} xs={24} sm={12} lg={8}>
            <KpiTile
              label={tile.label}
              value={tile.value}
              hint={tile.hint}
              loading={loading}
              error={error}
              onRetry={retry}
            />
          </Col>
        ))}
      </Row>

      <Row gutter={[16, 16]}>
        <Col xs={24} lg={12}>
          <Card title={t('dashboard.kam.reviewQueue')} extra={<GapTag gap="B3" />} style={{ height: '100%' }}>
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {t('dashboard.kam.reviewQueueBody')}
            </Typography.Paragraph>
          </Card>
        </Col>
        <Col xs={24} lg={12}>
          <Card title={t('dashboard.kam.recentlyActioned')} extra={<GapTag gap="B3/B4" />} style={{ height: '100%' }}>
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {t('dashboard.kam.recentlyActionedBody')}
            </Typography.Paragraph>
          </Card>
        </Col>
      </Row>
    </Space>
  );
}
