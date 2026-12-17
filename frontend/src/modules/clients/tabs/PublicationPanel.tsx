import { Alert, Card, Descriptions, Skeleton, Typography } from 'antd';
import dayjs from 'dayjs';
import { useTranslation } from 'react-i18next';
import { ErrorState } from '@/components/ErrorState';
import { GapTag } from '@/components/GapTag';
import { queryErrorText } from '@/components/queryHelpers';
import { useClientPublication } from '@/modules/clients/hooks';

function pretty(json: string): string {
  try {
    return JSON.stringify(JSON.parse(json), null, 2);
  } catch {
    return json;
  }
}

/**
 * FR-CL-18 — the live release. The snapshot is the approved bytes at that publication and is read
 * live from `GET …/onboarding/publication`. Trash and restore have no endpoint yet (gap B13), so the
 * viewer is read-only and says so.
 */
export function PublicationPanel({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const publication = useClientPublication(clientId);

  if (publication.isPending) {
    return (
      <Card size="small" title={t('clients.onboarding.publication')}>
        <Skeleton active paragraph={{ rows: 2 }} />
      </Card>
    );
  }

  if (publication.isError) {
    return (
      <Card size="small" title={t('clients.onboarding.publication')}>
        <ErrorState
          message={queryErrorText(publication.error, t)}
          onRetry={() => {
            void publication.refetch();
          }}
        />
      </Card>
    );
  }

  const data = publication.data;
  if (!data) {
    return (
      <Card size="small" title={t('clients.onboarding.publication')} extra={<GapTag gap="B13" />}>
        <Alert type="info" showIcon message={t('clients.onboarding.publicationNone')} />
      </Card>
    );
  }

  return (
    <Card size="small" title={t('clients.onboarding.publication')} extra={<GapTag gap="B13" />}>
      <Descriptions size="small" column={2}>
        <Descriptions.Item label={t('clients.onboarding.publication')}>
          {t('clients.onboarding.publicationNumber', { number: data.publicationNumber })}
        </Descriptions.Item>
        <Descriptions.Item label={t('clients.onboarding.configurationVersion')}>
          v{data.configurationVersion}
        </Descriptions.Item>
        <Descriptions.Item label={t('clients.onboarding.fingerprint')}>
          <Typography.Text code>{data.fingerprint}</Typography.Text>
        </Descriptions.Item>
        <Descriptions.Item label={t('clients.onboarding.publishedBy')}>
          {data.publishedBy}
        </Descriptions.Item>
        <Descriptions.Item label={t('clients.onboarding.publishedAt')}>
          {dayjs(data.publishedAt).format('YYYY-MM-DD HH:mm')}
        </Descriptions.Item>
      </Descriptions>

      <Typography.Paragraph type="secondary" style={{ marginTop: 8 }}>
        {t('clients.onboarding.snapshotGap')}
      </Typography.Paragraph>
      <Typography.Text strong>{t('clients.onboarding.snapshot')}</Typography.Text>
      <pre
        style={{
          marginTop: 8,
          padding: 12,
          maxHeight: 320,
          overflow: 'auto',
          fontSize: 12,
          borderRadius: 6,
          background: 'var(--of-color-surface-muted, #f5f5f5)',
        }}
      >
        {pretty(data.snapshotJson)}
      </pre>
    </Card>
  );
}
