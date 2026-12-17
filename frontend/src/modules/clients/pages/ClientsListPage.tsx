import type { TableProps } from 'antd';
import { Button, Card, Input, Select, Space, Tooltip } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router-dom';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { GapTag } from '@/components/GapTag';
import { PageHeader } from '@/components/PageHeader';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import { useClientList, useKamCandidates } from '@/modules/clients/hooks';
import type { ClientListParams } from '@/services/coreApi';
import type { ClientRecord } from '@/types/api';

function formatWhen(iso?: string | null): string {
  return iso ? dayjs(iso).format('YYYY-MM-DD HH:mm') : '—';
}

/**
 * FR-CL-01 — `/clients`. The paged client list: search, status and KAM filters, server paging and
 * server sort (the wire decides both). The onboarding-status filter is rendered disabled with the
 * B4 gap tag because `GET /api/v1/core/clients` binds no `onboardingStatus` parameter yet.
 */
export function ClientsListPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canRead = useCan('clients.read');
  const canWrite = useCan('clients.write');
  const canKam = useCan('clients.kam');

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState<string | undefined>(undefined);
  const [kamAgentId, setKamAgentId] = useState<string | undefined>(undefined);
  const [sort, setSort] = useState<ClientListParams['sort']>('clientCode');
  const [direction, setDirection] = useState<'asc' | 'desc'>('asc');

  const params = useMemo<ClientListParams>(
    () => ({
      pageNumber: page,
      pageSize,
      search: search.trim() || undefined,
      status,
      kamAgentId,
      sort,
      direction,
    }),
    [page, pageSize, search, status, kamAgentId, sort, direction],
  );

  const list = useClientList(params);
  const kams = useKamCandidates();
  const loading = canRead && list.isPending;

  const handleChange: TableProps<ClientRecord>['onChange'] = (pagination, _filters, sorter) => {
    setPage(pagination.current ?? 1);
    setPageSize(pagination.pageSize ?? 20);

    const single = Array.isArray(sorter) ? sorter[0] : sorter;
    const key = single?.columnKey;
    if (single?.order && typeof key === 'string') {
      setSort(key as ClientListParams['sort']);
      setDirection(single.order === 'descend' ? 'desc' : 'asc');
    } else {
      setSort('clientCode');
      setDirection('asc');
    }
  };

  const columns: ColumnsType<ClientRecord> = [
    {
      title: t('clients.list.columnCode'),
      dataIndex: 'clientCode',
      key: 'clientCode',
      sorter: true,
      render: (value: string, record) => <Link to={`/clients/${record.id}`}>{value}</Link>,
    },
    {
      title: t('clients.list.columnName'),
      dataIndex: 'clientNameEn',
      key: 'clientName',
      sorter: true,
    },
    {
      title: t('clients.list.columnStatus'),
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusTag kind="client" value={value} />,
    },
    {
      title: t('clients.list.columnKam'),
      dataIndex: 'kamName',
      key: 'kamName',
      render: (value?: string | null) => value || '—',
    },
    {
      title: t('clients.list.columnChecks'),
      dataIndex: 'checkCount',
      key: 'checkCount',
      align: 'right',
    },
    {
      title: t('clients.list.columnWorkflow'),
      key: 'workflow',
      render: (_value, record) =>
        record.caseflow ? `${record.caseflow.definitionId} v${record.caseflow.version}` : '—',
    },
    {
      title: t('clients.list.columnCountry'),
      dataIndex: 'countryCode',
      key: 'countryCode',
      render: (value?: string | null) => value || '—',
    },
    {
      title: t('clients.list.columnUpdated'),
      dataIndex: 'updatedAt',
      key: 'updatedAt',
      sorter: true,
      render: (value?: string | null) => formatWhen(value),
    },
  ];
  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <PageHeader
        title={t('clients.list.title')}
        subtitle={t('clients.list.subtitle')}
        extra={
          canWrite ? (
            <Button type="primary" onClick={() => navigate('/clients/new')}>
              {t('clients.list.newClient')}
            </Button>
          ) : undefined
        }
      />

      <Card size="small">
        <Space wrap size="small">
          <Input.Search
            allowClear
            value={search}
            onChange={(event) => {
              setSearch(event.target.value);
              setPage(1);
            }}
            placeholder={t('clients.list.searchPlaceholder')}
            aria-label={t('clients.list.searchLabel')}
            style={{ width: 260 }}
          />
          <Select
            allowClear
            value={status}
            onChange={(value) => {
              setStatus(value);
              setPage(1);
            }}
            placeholder={t('clients.list.statusFilter')}
            aria-label={t('clients.list.statusFilter')}
            style={{ width: 160 }}
            options={[
              { value: 'Active', label: t('status.client.Active') },
              { value: 'Inactive', label: t('status.client.Inactive') },
            ]}
          />
          {canKam ? (
            <Select
              allowClear
              showSearch
              optionFilterProp="label"
              value={kamAgentId}
              onChange={(value) => {
                setKamAgentId(value);
                setPage(1);
              }}
              placeholder={t('clients.list.kamFilter')}
              aria-label={t('clients.list.kamFilter')}
              style={{ width: 220 }}
              options={(kams.data?.items ?? []).map((item) => ({
                value: item.agentId,
                label: item.fullName,
              }))}
            />
          ) : null}
          <Tooltip title={t('clients.list.onboardingFilterGap')}>
            <span>
              <Select
                disabled
                placeholder={t('clients.list.onboardingFilter')}
                aria-label={t('clients.list.onboardingFilter')}
                style={{ width: 190 }}
              />
            </span>
          </Tooltip>
          <GapTag gap="B4" />
        </Space>
      </Card>

      <DataTable<ClientRecord>
        rowKey="id"
        loading={loading}
        error={canRead && list.isError ? queryErrorText(list.error, t) : undefined}
        onRetry={() => {
          void list.refetch();
        }}
        columns={columns}
        dataSource={list.data?.items ?? []}
        onChange={handleChange}
        scroll={{ x: 960 }}
        emptyText={t('clients.list.empty')}
        pagination={{
          current: page,
          pageSize,
          total: list.data?.pagination.totalRecords ?? 0,
          showSizeChanger: true,
        }}
      />
    </Space>
  );
}
