import { Alert, Button, Card, Modal, Popconfirm, Select, Space, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { Field } from '@/components/Field';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useAdoptCheck,
  useCheckDefinitions,
  useClientConfiguration,
  useRetireCheck,
} from '@/modules/clients/hooks';
import type { ClientCheck } from '@/types/api';

/**
 * FR-CL-12 — the client's checks. The list is the frozen copies the client actually runs, read from
 * the configuration; adopting copies a catalogue check, updating re-adopts its latest version, and
 * retiring removes it — all `checks.write`.
 */
export function ChecksTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canWrite = useCan('checks.write');

  const configuration = useClientConfiguration(clientId, false);
  const catalogue = useCheckDefinitions({ status: 'Published' });
  const adopt = useAdoptCheck(clientId);
  const retire = useRetireCheck(clientId);

  const [adoptOpen, setAdoptOpen] = useState(false);
  const [adoptId, setAdoptId] = useState<string | undefined>(undefined);
  const [failure, setFailure] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const run = async (action: () => Promise<unknown>) => {
    setSuccess(null);
    setFailure(null);
    try {
      await action();
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleAdopt = async () => {
    if (!adoptId) return;
    const chosen = catalogue.data?.items.find((item) => item.id === adoptId);

    setSuccess(null);
    setFailure(null);
    try {
      await adopt.mutateAsync({ checkDefinitionId: adoptId, version: chosen?.currentVersion });
      setAdoptOpen(false);
      setAdoptId(undefined);
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleUpdate = async (check: ClientCheck) => {
    const match = catalogue.data?.items.find((item) => item.checkCode === check.checkCode);
    if (!match) return;
    await run(() =>
      adopt.mutateAsync({ checkDefinitionId: match.id, version: match.currentVersion }),
    );
  };

  const columns: ColumnsType<ClientCheck> = [
    { title: t('clients.checks.columnCheck'), dataIndex: 'checkCode', key: 'checkCode' },
    { title: t('clients.checks.columnName'), dataIndex: 'checkNameEn', key: 'checkNameEn' },
    { title: t('clients.checks.columnFamily'), dataIndex: 'family', key: 'family' },
    {
      title: t('clients.checks.columnVersion'),
      key: 'version',
      render: (_value, record) => (
        <Space size="small">
          <span>v{record.version}</span>
          {record.updateAvailable ? (
            <span style={{ fontSize: 12 }}>
              — {t('clients.checks.updateAvailable', { latest: record.latestVersion })}
            </span>
          ) : null}
        </Space>
      ),
    },
    {
      title: t('clients.checks.columnStatus'),
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusTag kind="configuration" value={value} />,
    },
  ];

  if (canWrite) {
    columns.push({
      title: t('clients.checks.adopt'),
      key: 'actions',
      render: (_value, record) => {
        const match = catalogue.data?.items.find((item) => item.checkCode === record.checkCode);

        return (
          <Space size="small">
            {record.updateAvailable && match ? (
              <Button size="small" onClick={() => void handleUpdate(record)}>
                {t('clients.checks.update', { version: record.latestVersion })}
              </Button>
            ) : null}
            <Popconfirm
              title={t('clients.checks.retireConfirm', { code: record.checkCode })}
              onConfirm={() => void run(() => retire.mutateAsync(record.checkCode))}
            >
              <Button size="small" danger>
                {t('clients.checks.retire')}
              </Button>
            </Popconfirm>
          </Space>
        );
      },
    });
  }

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card
        size="small"
        title={t('clients.checks.title')}
        extra={
          canWrite ? (
            <Button size="small" type="primary" onClick={() => setAdoptOpen(true)}>
              {t('clients.checks.adopt')}
            </Button>
          ) : undefined
        }
      >
        <Typography.Paragraph type="secondary">{t('clients.checks.subtitle')}</Typography.Paragraph>

        {success ? (
          <Alert type="success" showIcon message={success} style={{ marginBottom: 12 }} />
        ) : null}
        {failure ? <Alert type="error" showIcon message={failure} style={{ marginBottom: 12 }} /> : null}

        <DataTable<ClientCheck>
          rowKey="id"
          loading={configuration.isPending}
          error={configuration.isError ? queryErrorText(configuration.error, t) : undefined}
          onRetry={() => {
            void configuration.refetch();
          }}
          columns={columns}
          dataSource={configuration.data?.checks ?? []}
          emptyText={t('clients.checks.empty')}
        />
      </Card>

      <Modal
        open={adoptOpen}
        title={t('clients.checks.adoptTitle')}
        okButtonProps={{ disabled: !adoptId, loading: adopt.isPending }}
        onOk={() => void handleAdopt()}
        onCancel={() => setAdoptOpen(false)}
        destroyOnClose
      >
        <Field label={t('clients.checks.select')} htmlFor="adopt-check">
          <Select
            id="adopt-check"
            showSearch
            optionFilterProp="label"
            value={adoptId}
            onChange={setAdoptId}
            style={{ width: '100%' }}
            notFoundContent={t('clients.checks.adoptEmpty')}
            options={(catalogue.data?.items ?? []).map((item) => ({
              value: item.id,
              label: `${item.checkCode} v${item.currentVersion}`,
            }))}
          />
        </Field>
      </Modal>
    </Space>
  );
}
