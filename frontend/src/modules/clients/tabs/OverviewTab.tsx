import { Alert, Button, Card, Col, Row, Space } from 'antd';
import dayjs from 'dayjs';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { KpiTile } from '@/components/KpiTile';
import { queryErrorText } from '@/components/queryHelpers';
import { useClientCounters } from '@/modules/clients/hooks';
import type { ClientRecord } from '@/types/api';

function formatWhen(iso?: string | null): string {
  return iso ? dayjs(iso).format('YYYY-MM-DD HH:mm') : '—';
}

/**
 * FR-CL-04 — the workspace overview: the eight client counters and the readiness summary. Counters
 * come from `GET …/clients/{id}/counters`; every tile is live or shows the failure, never a sample.
 */
export function OverviewTab({ clientId, client }: { clientId: string; client: ClientRecord }) {
  const { t } = useTranslation();
  const counters = useClientCounters(clientId);
  const loading = counters.isPending;
  const error = counters.isError ? queryErrorText(counters.error, t) : undefined;
  const retry = () => {
    void counters.refetch();
  };
  const data = counters.data;

  const tiles = [
    { key: 'forms', label: t('clients.overview.forms'), value: data?.forms },
    { key: 'applications', label: t('clients.overview.applications'), value: data?.applications },
    {
      key: 'inProgress',
      label: t('clients.overview.applicationsInProgress'),
      value: data?.applicationsInProgress,
    },
    {
      key: 'partners',
      label: t('clients.overview.businessPartners'),
      value: data?.businessPartners,
    },
    { key: 'users', label: t('clients.overview.clientUsers'), value: data?.clientUsers },
    {
      key: 'codes',
      label: t('clients.overview.referenceCodes'),
      value: data?.referenceCodes,
    },
    { key: 'feedback', label: t('clients.overview.feedback'), value: data?.feedback },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Row gutter={[16, 16]}>
        {tiles.map((tile) => (
          <Col key={tile.key} xs={24} sm={12} lg={6}>
            <KpiTile
              label={tile.label}
              value={tile.value}
              loading={loading}
              error={error}
              onRetry={retry}
            />
          </Col>
        ))}
        <Col xs={24} sm={12} lg={6}>
          <KpiTile
            label={t('clients.overview.lastReferenceCodeUsedAt')}
            value={formatWhen(data?.lastReferenceCodeUsedAt)}
            loading={loading}
            error={error}
            onRetry={retry}
          />
        </Col>
      </Row>

      <Row gutter={[16, 16]}>
        <Col xs={24} lg={12}>
          <Card size="small" title={t('clients.overview.readiness')} style={{ height: '100%' }}>
            {client.ready ? (
              <Alert type="success" showIcon message={t('clients.overview.ready')} />
            ) : (
              <Alert
                type="warning"
                showIcon
                message={t('clients.overview.notReady')}
                description={
                  client.missing && client.missing.length > 0
                    ? t('clients.overview.missing', { items: client.missing.join(', ') })
                    : undefined
                }
              />
            )}
            <div style={{ marginTop: 12 }}>
              <Link to={`/clients/${clientId}?tab=onboarding`}>
                <Button type="link" size="small" style={{ paddingInline: 0 }}>
                  {t('clients.overview.openOnboarding')}
                </Button>
              </Link>
            </div>
          </Card>
        </Col>

        <Col xs={24} lg={12}>
          <Card size="small" title={t('clients.overview.profile')} style={{ height: '100%' }}>
            <Space direction="vertical" size={4} style={{ width: '100%' }}>
              <div>
                <strong>{t('clients.overview.country')}: </strong>
                {client.countryCode || t('clients.overview.countryNone')}
              </div>
              <div>
                <strong>{t('clients.overview.checks')}: </strong>
                {client.checkCount}
              </div>
              <div>
                <strong>{t('clients.overview.workflow')}: </strong>
                {client.caseflow
                  ? `${client.caseflow.definitionId} v${client.caseflow.version}`
                  : t('clients.overview.noWorkflow')}
              </div>
              <div>
                <strong>{t('clients.overview.created')}: </strong>
                {formatWhen(client.createdAt)}
              </div>
              <div>
                <strong>{t('clients.overview.updated')}: </strong>
                {formatWhen(client.updatedAt)}
              </div>
              {client.deactivatedAt ? (
                <div>
                  <strong>{t('clients.overview.deactivated')}: </strong>
                  {formatWhen(client.deactivatedAt)}
                </div>
              ) : null}
            </Space>
          </Card>
        </Col>
      </Row>
    </Space>
  );
}
