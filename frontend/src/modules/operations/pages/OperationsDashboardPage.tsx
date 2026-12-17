import type { TFunction } from 'i18next';
import type { ReactNode } from 'react';
import { Alert, Card, Col, Row, Skeleton, Space, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useTranslation } from 'react-i18next';
import { useAuth } from '@/app/AuthProvider';
import { ErrorState } from '@/components/ErrorState';
import { GapTag } from '@/components/GapTag';
import { KpiTile } from '@/components/KpiTile';
import { queryErrorText } from '@/components/queryHelpers';
import {
  canReadCaseDesk,
  useCompletedCases,
  useMyWorklist,
  useOpenInsufficiencies,
  usePendingCases,
  useQaInsufficiencies,
  useTeamCaseload,
  useTotalCases,
  useUnassignedInsufficiencies,
  useVerificationInProgress,
} from '@/modules/operations/hooks';
import type { CaseListRow, InsufficiencyListRow, SlaBand, StaffListRow } from '@/types/api';

const SLA_BANDS: SlaBand[] = ['Green', 'Amber', 'Red', 'Purple', 'Black'];

const BAND_COLOR: Record<string, string> = {
  Green: 'green',
  Amber: 'gold',
  Red: 'red',
  Purple: 'purple',
  Black: 'default',
};

/** The slice of a TanStack result the tiles and tables read; keeps the sub-components decoupled. */
interface QuerySlice<TData> {
  data?: TData;
  isPending: boolean;
  isError: boolean;
  error: unknown;
  refetch: () => unknown;
}

interface CountData {
  totalCount: number;
}

function formatWhen(iso?: string | null): string {
  return iso ? dayjs(iso).format('YYYY-MM-DD HH:mm') : '—';
}

function countTile(query: QuerySlice<CountData>, t: TFunction) {
  return {
    value: query.data?.totalCount,
    loading: query.isPending,
    error: query.isError ? queryErrorText(query.error, t) : undefined,
    onRetry: () => {
      void query.refetch();
    },
  };
}

/** One table card: loading skeleton, inline failure with retry, or the live rows. */
function ListCard<T extends object>({
  title,
  query,
  columns,
  emptyText,
  rowKey,
  extra,
}: {
  title: string;
  query: QuerySlice<{ items: T[] }>;
  columns: ColumnsType<T>;
  emptyText: string;
  rowKey: keyof T & string;
  extra?: ReactNode;
}) {
  const { t } = useTranslation();

  return (
    <Card title={title} extra={extra} style={{ height: '100%' }}>
      {query.isError ? (
        <ErrorState
          message={queryErrorText(query.error, t)}
          onRetry={() => {
            void query.refetch();
          }}
        />
      ) : (
        <Table<T>
          rowKey={rowKey}
          size="small"
          loading={query.isPending}
          columns={columns}
          dataSource={query.data?.items ?? []}
          pagination={false}
          scroll={{ x: 640 }}
          locale={{ emptyText }}
        />
      )}
    </Card>
  );
}

/** FR-DO-07: open insufficiencies grouped by the SLA band of their live clock. */
function SlaPressureCard({
  query,
}: {
  query: QuerySlice<{ totals: { byBand: Partial<Record<SlaBand, number>> } }>;
}) {
  const { t } = useTranslation();
  const byBand = query.data?.totals.byBand;
  const total = SLA_BANDS.reduce((sum, band) => sum + (byBand?.[band] ?? 0), 0);

  return (
    <Card title={t('dashboard.operations.slaPressure')} style={{ height: '100%' }}>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('dashboard.operations.slaPressureHint')}
      </Typography.Paragraph>
      {query.isError ? (
        <ErrorState
          message={queryErrorText(query.error, t)}
          onRetry={() => {
            void query.refetch();
          }}
        />
      ) : query.isPending ? (
        <Skeleton active paragraph={{ rows: 4 }} title={false} />
      ) : total === 0 ? (
        <Typography.Text type="secondary">{t('dashboard.operations.slaEmpty')}</Typography.Text>
      ) : (
        <Space direction="vertical" size="small" style={{ width: '100%' }}>
          {SLA_BANDS.map((band) => (
            <div key={band} style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
              <Tag color={BAND_COLOR[band] ?? 'default'} style={{ marginInlineEnd: 0 }}>
                {band}
              </Tag>
              <Typography.Text strong style={{ fontVariantNumeric: 'tabular-nums' }}>
                {byBand?.[band] ?? 0}
              </Typography.Text>
            </div>
          ))}
        </Space>
      )}
    </Card>
  );
}

/**
 * `/operations` — the operations board (FR-DO-01 … FR-DO-12). Case tiles read CaseEngine through
 * the `CaseDeskRead` roles (`canReadCaseDesk`); the insufficiencies tiles read InsuffEngine, which
 * every staff token may call. There is no `/api/cases/summary` (gap B5), so each case count is its
 * own filtered `totalCount` and the screen says so.
 */
export function OperationsDashboardPage() {
  const { t } = useTranslation();
  const { user, can } = useAuth();
  const caseDesk = canReadCaseDesk(user);
  const canReadUsers = can('users.read');

  const totalCases = useTotalCases();
  const completedCases = useCompletedCases();
  const verification = useVerificationInProgress();
  const pendingCases = usePendingCases();
  const myWorklist = useMyWorklist();
  const openInsufficiencies = useOpenInsufficiencies();
  const qaInsufficiencies = useQaInsufficiencies();
  const unassigned = useUnassignedInsufficiencies();
  const teamCaseload = useTeamCaseload();

  const caseColumns: ColumnsType<CaseListRow> = [
    {
      title: t('dashboard.operations.columns.reference'),
      dataIndex: 'referenceNumber',
      key: 'referenceNumber',
      width: 150,
    },
    {
      title: t('dashboard.operations.columns.applicant'),
      dataIndex: 'applicantName',
      key: 'applicantName',
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.operations.columns.stage'),
      dataIndex: 'stage',
      key: 'stage',
      width: 120,
      render: (value: string) => <Tag>{value}</Tag>,
    },
    {
      title: t('dashboard.operations.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: 120,
    },
    {
      title: t('dashboard.operations.columns.submitted'),
      dataIndex: 'submittedAt',
      key: 'submittedAt',
      width: 150,
      render: (value?: string | null) => formatWhen(value),
    },
  ];

  const insuffColumns: ColumnsType<InsufficiencyListRow> = [
    {
      title: t('dashboard.operations.columns.reference'),
      dataIndex: 'referenceNumber',
      key: 'referenceNumber',
      width: 150,
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.operations.columns.applicant'),
      dataIndex: 'applicantName',
      key: 'applicantName',
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.operations.columns.type'),
      dataIndex: 'type',
      key: 'type',
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.operations.columns.band'),
      dataIndex: 'band',
      key: 'band',
      width: 100,
      render: (value: string) => <Tag color={BAND_COLOR[value] ?? 'default'}>{value}</Tag>,
    },
    {
      title: t('dashboard.operations.columns.raised'),
      dataIndex: 'raisedAt',
      key: 'raisedAt',
      width: 150,
      render: (value?: string | null) => formatWhen(value),
    },
    {
      title: t('dashboard.operations.columns.assigned'),
      dataIndex: 'assignedTo',
      key: 'assignedTo',
      render: (value?: string | null) => value ?? '—',
    },
  ];

  const staffColumns: ColumnsType<StaffListRow> = [
    { title: t('dashboard.operations.columns.employee'), dataIndex: 'employeeName', key: 'employeeName' },
    {
      title: t('dashboard.operations.columns.employeeCode'),
      dataIndex: 'employeeCode',
      key: 'employeeCode',
      width: 120,
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.operations.columns.roles'),
      dataIndex: 'roleCodes',
      key: 'roleCodes',
      render: (roles: string[]) =>
        roles.length ? (
          <Space size={[4, 4]} wrap>
            {roles.map((role) => (
              <Tag key={role} style={{ marginInlineEnd: 0 }}>
                {role}
              </Tag>
            ))}
          </Space>
        ) : (
          '—'
        ),
    },
    {
      title: t('dashboard.operations.openCaseload'),
      dataIndex: 'openCaseload',
      key: 'openCaseload',
      width: 130,
      render: (value?: number | null) => value ?? '—',
    },
  ];

  const caseTiles = [
    { key: 'total', label: t('dashboard.operations.totalCases'), hint: t('dashboard.operations.totalCasesHint'), ...countTile(totalCases, t) },
    {
      key: 'validation',
      label: t('dashboard.operations.casesUnderValidation'),
      hint: t('dashboard.operations.casesUnderValidationHint'),
      ...countTile(pendingCases, t),
    },
    {
      key: 'verification',
      label: t('dashboard.operations.verificationInProgress'),
      hint: t('dashboard.operations.verificationInProgressHint'),
      ...countTile(verification, t),
    },
    {
      key: 'completed',
      label: t('dashboard.operations.completedCases'),
      hint: t('dashboard.operations.completedCasesHint'),
      ...countTile(completedCases, t),
    },
  ];

  const insuffTiles = [
    {
      key: 'open',
      label: t('dashboard.operations.insufficiencyPending'),
      hint: t('dashboard.operations.insufficiencyPendingHint'),
      value: openInsufficiencies.data?.totals.open,
      loading: openInsufficiencies.isPending,
      error: openInsufficiencies.isError ? queryErrorText(openInsufficiencies.error, t) : undefined,
      onRetry: () => {
        void openInsufficiencies.refetch();
      },
    },
    {
      key: 'qa',
      label: t('dashboard.operations.awaitingQa'),
      hint: t('dashboard.operations.awaitingQaHint'),
      ...countTile(qaInsufficiencies, t),
    },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <div>
        <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
          {t('dashboard.operations.title')}
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 4 }}>
          {t('dashboard.operations.subtitle')}
        </Typography.Paragraph>
        {caseDesk ? (
          <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginBottom: 0 }}>
            {t('dashboard.operations.casesScopeGap', { gap: 'B5' })} <GapTag gap="B5" />
          </Typography.Paragraph>
        ) : null}
      </div>

      {!caseDesk ? <Alert type="info" showIcon message={t('dashboard.operations.caseDeskNotice')} /> : null}

      <Row gutter={[16, 16]}>
        {caseDesk
          ? caseTiles.map((tile) => (
              <Col key={tile.key} xs={24} sm={12} xl={6}>
                <KpiTile
                  label={tile.label}
                  value={tile.value}
                  hint={tile.hint}
                  loading={tile.loading}
                  error={tile.error}
                  onRetry={tile.onRetry}
                />
              </Col>
            ))
          : null}
        {insuffTiles.map((tile) => (
          <Col key={tile.key} xs={24} sm={12} xl={6}>
            <KpiTile
              label={tile.label}
              value={tile.value}
              hint={tile.hint}
              loading={tile.loading}
              error={tile.error}
              onRetry={tile.onRetry}
            />
          </Col>
        ))}
      </Row>

      <Row gutter={[16, 16]}>
        <Col xs={24} lg={12}>
          <SlaPressureCard query={openInsufficiencies} />
        </Col>
        <Col xs={24} lg={12}>
          <ListCard<InsufficiencyListRow>
            title={t('dashboard.operations.unassigned')}
            query={unassigned}
            columns={insuffColumns}
            rowKey="id"
            emptyText={t('dashboard.operations.unassignedEmpty')}
          />
        </Col>
      </Row>

      {caseDesk ? (
        <Row gutter={[16, 16]}>
          <Col xs={24} lg={12}>
            <ListCard<CaseListRow>
              title={t('dashboard.operations.myWorklist')}
              query={myWorklist}
              columns={caseColumns}
              rowKey="id"
              emptyText={t('dashboard.operations.myWorklistEmpty')}
            />
          </Col>
          <Col xs={24} lg={12}>
            <ListCard<CaseListRow>
              title={t('dashboard.operations.waitingOnApplicant')}
              query={pendingCases}
              columns={caseColumns}
              rowKey="id"
              emptyText={t('dashboard.operations.waitingOnApplicantEmpty')}
            />
          </Col>
        </Row>
      ) : null}

      <Row gutter={[16, 16]}>
        <Col xs={24}>
          {canReadUsers ? (
            <ListCard<StaffListRow>
              title={t('dashboard.operations.teamCaseload')}
              query={teamCaseload}
              columns={staffColumns}
              rowKey="userId"
              emptyText={t('dashboard.operations.teamCaseloadEmpty')}
            />
          ) : (
            <Card title={t('dashboard.operations.teamCaseload')}>
              <Typography.Text type="secondary">{t('common.notAvailableForRole')}</Typography.Text>
            </Card>
          )}
        </Col>
      </Row>
    </Space>
  );
}

