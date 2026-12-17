import { Alert, Card, Space, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { queryErrorText } from '@/components/queryHelpers';
import { useClientReview } from '@/modules/clients/hooks';
import type {
  ReviewCheckItem,
  ReviewPackageItem,
  ReviewPersonalDataItem,
} from '@/types/api';

/**
 * FR-CL-17 — the reviewer's screen. It shows what a publication would release and, when something is
 * missing, exactly which rule blocks it (`blockingIssues`), so the author is never refused without a
 * reason. Gated on `clients.review` — the hook never fires without it.
 */
export function ReviewPanel({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canReview = useCan('clients.review');
  const review = useClientReview(clientId);

  if (!canReview) {
    return (
      <Card size="small" title={t('clients.onboarding.review')}>
        <Alert type="info" showIcon message={t('clients.onboarding.reviewDenied')} />
      </Card>
    );
  }

  const data = review.data;

  const checkColumns: ColumnsType<ReviewCheckItem> = [
    { title: t('clients.checks.columnCheck'), dataIndex: 'checkCode', key: 'checkCode' },
    { title: t('clients.checks.columnName'), dataIndex: 'checkNameEn', key: 'checkNameEn' },
    { title: t('clients.checks.columnFamily'), dataIndex: 'family', key: 'family' },
    { title: t('clients.checks.columnVersion'), dataIndex: 'version', key: 'version' },
  ];

  const packageColumns: ColumnsType<ReviewPackageItem> = [
    { title: t('clients.packages.columnPackage'), dataIndex: 'packageCode', key: 'packageCode' },
    { title: t('clients.packages.columnVersion'), dataIndex: 'version', key: 'version' },
    { title: t('clients.packages.columnPrices'), key: 'prices',
      render: (_value, record) =>
        record.prices.map((price) => `${price.amount} ${price.currencyCode}`).join(' · ') || '—' },
  ];

  const personalColumns: ColumnsType<ReviewPersonalDataItem> = [
    { title: t('clients.personalData.columnFieldCode'), dataIndex: 'fieldCode', key: 'fieldCode' },
    { title: t('clients.personalData.columnLabelEn'), dataIndex: 'labelEn', key: 'labelEn' },
    { title: t('clients.personalData.columnFieldType'), dataIndex: 'fieldType', key: 'fieldType' },
    { title: t('clients.personalData.columnVersion'), dataIndex: 'version', key: 'version' },
    { title: t('clients.personalData.columnRequired'), dataIndex: 'isRequired', key: 'isRequired',
      render: (value: boolean) => (value ? t('clients.personalData.required') : t('clients.personalData.optional')) },
  ];

  return (
    <Card
      size="small"
      title={t('clients.onboarding.review')}
      loading={review.isPending}
      style={{ width: '100%' }}
    >
      {review.isError ? (
        <Alert type="error" showIcon message={queryErrorText(review.error, t)} />
      ) : data ? (
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          {data.blockingIssues.length > 0 ? (
            <Alert
              type="warning"
              showIcon
              message={t('clients.onboarding.blockingIssues')}
              description={
                <ul style={{ margin: 0, paddingInlineStart: 18 }}>
                  {data.blockingIssues.map((issue) => (
                    <li key={issue}>{issue}</li>
                  ))}
                </ul>
              }
            />
          ) : (
            <Alert type="success" showIcon message={t('clients.onboarding.noBlockingIssues')} />
          )}

          <div>
            <Typography.Text strong>{t('clients.onboarding.reviewLocation')}: </Typography.Text>
            {data.countryName || data.countryCode || '—'}
            {data.caseflowDefinitionId ? (
              <>
                {' · '}
                <Typography.Text strong>{t('clients.onboarding.boundWorkflow')}: </Typography.Text>
                {data.caseflowDefinitionId} v{data.caseflowVersion}
              </>
            ) : null}
          </div>

          <div>
            <Typography.Text strong>{t('clients.onboarding.reviewChecks')}</Typography.Text>
            <DataTable<ReviewCheckItem>
              rowKey="checkCode"
              columns={checkColumns}
              dataSource={data.checks}
              emptyText={t('clients.checks.empty')}
              columnVisibility={false}
            />
          </div>

          <div>
            <Typography.Text strong>{t('clients.onboarding.reviewPackages')}</Typography.Text>
            <DataTable<ReviewPackageItem>
              rowKey="packageId"
              columns={packageColumns}
              dataSource={data.packages}
              emptyText={t('clients.packages.empty')}
              columnVisibility={false}
            />
          </div>

          <div>
            <Typography.Text strong>{t('clients.onboarding.reviewPersonalData')}</Typography.Text>
            <DataTable<ReviewPersonalDataItem>
              rowKey="fieldCode"
              columns={personalColumns}
              dataSource={data.personalDataFields}
              emptyText={t('clients.personalData.empty')}
              columnVisibility={false}
            />
          </div>
        </Space>
      ) : null}
    </Card>
  );
}
