import { Alert, Card, Input, Space, Typography } from 'antd';
import type { TableProps } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { queryErrorText } from '@/components/queryHelpers';
import { useClientAudit } from '@/modules/clients/hooks';
import type { AuditListParams } from '@/services/coreApi';
import type { ClientAuditEntry } from '@/types/api';

/**
 * FR-CL-11 — the client's own audit trail. It is filtered by client and survives the actor leaving;
 * it needs `clientaudit.read` (not `audit.read`), so a role without the code fires no request and is
 * told which permission the trail requires.
 */
export function AuditTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canRead = useCan('clientaudit.read');

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [action, setAction] = useState('');
  const [entityType, setEntityType] = useState('');

  const params = useMemo<AuditListParams>(
    () => ({
      pageNumber: page,
      pageSize,
      action: action.trim() || undefined,
      entityType: entityType.trim() || undefined,
    }),
    [page, pageSize, action, entityType],
  );

  const audit = useClientAudit(clientId, params);

  const handleChange: TableProps<ClientAuditEntry>['onChange'] = (pagination) => {
    setPage(pagination.current ?? 1);
    setPageSize(pagination.pageSize ?? 20);
  };

  const columns: ColumnsType<ClientAuditEntry> = [
    {
      title: t('clients.audit.columnOccurred'),
      dataIndex: 'occurredAt',
      key: 'occurredAt',
      render: (value: string) => dayjs(value).format('YYYY-MM-DD HH:mm'),
    },
    { title: t('clients.audit.columnAction'), dataIndex: 'action', key: 'action' },
    { title: t('clients.audit.columnEntity'), dataIndex: 'entityType', key: 'entityType' },
    {
      title: t('clients.audit.columnVersion'),
      dataIndex: 'configurationVersion',
      key: 'configurationVersion',
      render: (value: number) => `v${value}`,
    },
    { title: t('clients.audit.columnSummary'), dataIndex: 'summary', key: 'summary' },
    { title: t('clients.audit.columnActor'), dataIndex: 'actorName', key: 'actorName' },
  ];

  if (!canRead) {
    return (
      <Card size="small" title={t('clients.audit.title')}>
        <Alert type="info" showIcon message={t('clients.audit.denied')} />
      </Card>
    );
  }

  return (
    <Card size="small" title={t('clients.audit.title')}>
      <Typography.Paragraph type="secondary">{t('clients.audit.subtitle')}</Typography.Paragraph>

      <Space wrap size="small" style={{ marginBottom: 12 }}>
        <Input
          allowClear
          value={action}
          onChange={(event) => {
            setAction(event.target.value);
            setPage(1);
          }}
          placeholder={t('clients.audit.allActions')}
          aria-label={t('clients.audit.columnAction')}
          style={{ width: 200 }}
        />
        <Input
          allowClear
          value={entityType}
          onChange={(event) => {
            setEntityType(event.target.value);
            setPage(1);
          }}
          placeholder={t('clients.audit.allEntities')}
          aria-label={t('clients.audit.columnEntity')}
          style={{ width: 200 }}
        />
      </Space>

      <DataTable<ClientAuditEntry>
        rowKey="id"
        loading={audit.isPending}
        error={audit.isError ? queryErrorText(audit.error, t) : undefined}
        onRetry={() => {
          void audit.refetch();
        }}
        columns={columns}
        dataSource={audit.data?.items ?? []}
        onChange={handleChange}
        scroll={{ x: 960 }}
        emptyText={t('clients.audit.empty')}
        pagination={{
          current: page,
          pageSize,
          total: audit.data?.pagination.totalRecords ?? 0,
          showSizeChanger: true,
        }}
      />
    </Card>
  );
}
