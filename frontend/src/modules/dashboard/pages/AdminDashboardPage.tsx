import type { UseQueryResult } from '@tanstack/react-query';
import { Button, Card, Col, Empty, List, Progress, Row, Skeleton, Space, Table, Tag, Tooltip, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useTranslation } from 'react-i18next';
import { useAuth } from '@/app/AuthProvider';
import { ErrorState } from '@/components/ErrorState';
import { GapTag } from '@/components/GapTag';
import { KpiTile } from '@/components/KpiTile';
import { queryErrorText } from '@/components/queryHelpers';
import { useOnboardingReport, useRecentActivity, useRecentClients } from '@/modules/dashboard/hooks';
import type { AuditEntry, ClientListRow, OnboardingReport, V1Page } from '@/types/api';

/** FR-DA-08: five most recently updated clients. Kept module-level so the query key stays stable. */
const RECENT_CLIENTS_PARAMS = { sort: 'updatedAt', direction: 'desc', pageSize: 5 } as const;
/** FR-DA-11: the latest activity rows; the endpoint caps the page server-side. */
const RECENT_ACTIVITY_PARAMS = { pageSize: 8 } as const;

const BREAKDOWN_KEYS = ['draft', 'submitted', 'rejected', 'approved', 'published'] as const;

const CLIENT_STATUS_COLOR: Record<string, string> = { Active: 'green', Inactive: 'default' };

function formatWhen(iso?: string | null): string {
  return iso ? dayjs(iso).format('YYYY-MM-DD HH:mm') : '—';
}

/** FR-DA-10: the onboarding pipeline as five counted bars, each with its share of clients on record. */
function BreakdownCard({
  data,
  loading,
  error,
  onRetry,
}: {
  data?: OnboardingReport;
  loading: boolean;
  error?: string;
  onRetry: () => void;
}) {
  const { t } = useTranslation();
  const total = data?.total ?? 0;

  return (
    <Card title={t('dashboard.admin.breakdown')} style={{ height: '100%' }}>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('dashboard.admin.breakdownHint')}
      </Typography.Paragraph>
      {error ? (
        <ErrorState message={error} onRetry={onRetry} />
      ) : loading ? (
        <Skeleton active paragraph={{ rows: 5 }} title={false} />
      ) : !data || total === 0 ? (
        <Empty description={t('dashboard.admin.breakdownEmpty')} />
      ) : (
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          {BREAKDOWN_KEYS.map((key) => {
            const count = data[key];
            const percent = total > 0 ? Math.round((count / total) * 100) : 0;
            const label = t(`dashboard.admin.status.${key}`);
            return (
              <div key={key}>
                <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
                  <Typography.Text>{label}</Typography.Text>
                  <Typography.Text type="secondary">
                    {t('dashboard.admin.breakdownShare', { count, total })}
                  </Typography.Text>
                </div>
                <Progress percent={percent} showInfo={false} size="small" aria-label={label} />
              </div>
            );
          })}
        </Space>
      )}
    </Card>
  );
}

/**
 * FR-DA-09: the administrative queue as four counted lines. The per-client next action (who is
 * stuck and on what) needs the review-queue endpoint (backend gap B3/B4), so the card stays a set
 * of counts and says so — no invented client list.
 */
function PendingCard({
  data,
  loading,
  error,
  onRetry,
}: {
  data?: OnboardingReport;
  loading: boolean;
  error?: string;
  onRetry: () => void;
}) {
  const { t } = useTranslation();

  const rows = [
    { key: 'draft', label: t('dashboard.admin.pendingDraft'), count: data?.draft },
    { key: 'review', label: t('dashboard.admin.pendingReview'), count: data?.awaitingReview },
    { key: 'rejected', label: t('dashboard.admin.pendingRejected'), count: data?.rejected },
    { key: 'publish', label: t('dashboard.admin.pendingPublish'), count: data?.liveWithUnpublishedChanges },
  ];

  return (
    <Card title={t('dashboard.admin.pendingActions')} style={{ height: '100%' }}>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('dashboard.admin.pendingActionsHint')}
      </Typography.Paragraph>
      {error ? (
        <ErrorState message={error} onRetry={onRetry} />
      ) : loading ? (
        <Skeleton active paragraph={{ rows: 4 }} title={false} />
      ) : (
        <>
          <Space direction="vertical" size="small" style={{ width: '100%' }}>
            {rows.map((row) => (
              <div key={row.key} style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
                <Typography.Text>{row.label}</Typography.Text>
                <Typography.Text strong style={{ fontVariantNumeric: 'tabular-nums' }}>
                  {row.count ?? '—'}
                </Typography.Text>
              </div>
            ))}
          </Space>
          <Typography.Paragraph type="secondary" style={{ fontSize: 12, margin: 'var(--of-space-md) 0 0' }}>
            {t('dashboard.admin.pendingNextActionGap', { gap: 'B3/B4' })} <GapTag gap="B3/B4" />
          </Typography.Paragraph>
        </>
      )}
    </Card>
  );
}

/**
 * FR-DA-12: quick actions, each gated on the permission its target screen will use. They render
 * disabled until Wave 3 (clients) and Wave 5 (users) register the routes, so the button never
 * navigates to a 404.
 */
function QuickActionsCard() {
  const { t } = useTranslation();
  const { can } = useAuth();
  const canWriteClients = can('clients.write');
  const canWriteUsers = can('users.write');

  return (
    <Card title={t('dashboard.admin.quickActions')}>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('dashboard.admin.quickActionsHint')}
      </Typography.Paragraph>
      {!canWriteClients && !canWriteUsers ? (
        <Typography.Text type="secondary">{t('common.notAvailableForRole')}</Typography.Text>
      ) : (
        <Space wrap>
          {canWriteClients ? (
            <>
              <Tooltip title={t('dashboard.admin.opensInWave3')}>
                <span>
                  <Button disabled>{t('dashboard.admin.addClient')}</Button>
                </span>
              </Tooltip>
              <Tooltip title={t('dashboard.admin.opensInWave3')}>
                <span>
                  <Button disabled>{t('dashboard.admin.onboardClient')}</Button>
                </span>
              </Tooltip>
            </>
          ) : null}
          {canWriteUsers ? (
            <Tooltip title={t('dashboard.admin.opensInWave5')}>
              <span>
                <Button disabled>{t('dashboard.admin.inviteUser')}</Button>
              </span>
            </Tooltip>
          ) : null}
        </Space>
      )}
    </Card>
  );
}

/** FR-DA-08: the five most recently updated clients from the live client master. */
function ClientsTable({ query }: { query: UseQueryResult<V1Page<ClientListRow>> }) {
  const { t } = useTranslation();

  const columns: ColumnsType<ClientListRow> = [
    { title: t('dashboard.columns.clientCode'), dataIndex: 'clientCode', key: 'clientCode', width: 110 },
    {
      title: t('dashboard.columns.clientName'),
      dataIndex: 'clientNameEn',
      key: 'clientName',
      render: (_value: unknown, row: ClientListRow) => (
        <div>
          <div>{row.clientNameEn}</div>
          {row.clientNameAr ? (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {row.clientNameAr}
            </Typography.Text>
          ) : null}
        </div>
      ),
    },
    {
      title: t('dashboard.columns.status'),
      dataIndex: 'status',
      key: 'status',
      width: 110,
      render: (value: string) => <Tag color={CLIENT_STATUS_COLOR[value] ?? 'default'}>{value}</Tag>,
    },
    {
      title: t('dashboard.columns.kam'),
      dataIndex: 'kamName',
      key: 'kamName',
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.columns.country'),
      dataIndex: 'countryCode',
      key: 'countryCode',
      width: 90,
      render: (value?: string | null) => value ?? '—',
    },
    {
      title: t('dashboard.columns.updated'),
      dataIndex: 'updatedAt',
      key: 'updatedAt',
      width: 150,
      render: (value?: string | null) => formatWhen(value),
    },
  ];

  return (
    <Card title={t('dashboard.admin.recentClients')} extra={<GapTag gap="B4" />} style={{ height: '100%' }}>
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('dashboard.admin.recentClientsGap')}
      </Typography.Paragraph>
      {query.isError ? (
        <ErrorState
          message={queryErrorText(query.error, t)}
          onRetry={() => {
            void query.refetch();
          }}
        />
      ) : (
        <Table<ClientListRow>
          rowKey="id"
          size="small"
          loading={query.isPending}
          columns={columns}
          dataSource={query.data?.items ?? []}
          pagination={false}
          scroll={{ x: 720 }}
          locale={{ emptyText: t('dashboard.admin.recentClientsEmpty') }}
        />
      )}
    </Card>
  );
}

/**
 * FR-DA-11: the recent activity feed. Only readers of the audit log see rows; every other role
 * gets the shared notice and the query never fires (the hook is gated on `audit.read` too).
 */
function ActivityFeed({ query }: { query: UseQueryResult<V1Page<AuditEntry>> }) {
  const { t } = useTranslation();
  const { can } = useAuth();
  const canReadAudit = can('audit.read');

  return (
    <Card title={t('dashboard.admin.recentActivity')} style={{ height: '100%' }}>
      {!canReadAudit ? (
        <Typography.Text type="secondary">{t('common.notAvailableForRole')}</Typography.Text>
      ) : query.isError ? (
        <ErrorState
          message={queryErrorText(query.error, t)}
          onRetry={() => {
            void query.refetch();
          }}
        />
      ) : (
        <List
          size="small"
          loading={query.isPending}
          dataSource={query.data?.items ?? []}
          locale={{ emptyText: t('dashboard.admin.activityEmpty') }}
          renderItem={(entry: AuditEntry) => (
            <List.Item key={entry.id}>
              <List.Item.Meta
                title={entry.summary ?? entry.action}
                description={
                  <Space size={4} wrap>
                    <span>{entry.actorName ?? '—'}</span>
                    <span>·</span>
                    <span>{formatWhen(entry.occurredAt)}</span>
                    {entry.entityType ? (
                      <Tag style={{ marginInlineEnd: 0 }}>{entry.entityType}</Tag>
                    ) : null}
                  </Space>
                }
              />
            </List.Item>
          )}
        />
      )}
    </Card>
  );
}

/**
 * `/dashboard` — the admin board (FR-DA-01 … FR-DA-13). Every number comes from the live
 * onboarding report; there is no dashboard endpoint, so the screen assembles the counts here and
 * names the gaps where a per-client drilldown does not exist yet.
 */
export function AdminDashboardPage() {
  const { t } = useTranslation();
  const report = useOnboardingReport();
  const clients = useRecentClients(RECENT_CLIENTS_PARAMS);
  const activity = useRecentActivity(RECENT_ACTIVITY_PARAMS);

  const data = report.data;
  const reportError = report.isError ? queryErrorText(report.error, t) : undefined;
  const reportLoading = report.isPending;
  const retryReport = () => {
    void report.refetch();
  };

  const tiles = [
    {
      key: 'total',
      label: t('dashboard.admin.totalClients'),
      value: data?.total,
      hint: t('dashboard.admin.totalClientsHint'),
    },
    { key: 'draft', label: t('dashboard.admin.draftClients'), value: data?.draft },
    { key: 'review', label: t('dashboard.admin.awaitingReview'), value: data?.awaitingReview },
    { key: 'rejected', label: t('dashboard.admin.rejectedClients'), value: data?.rejected },
    { key: 'approved', label: t('dashboard.admin.approvedClients'), value: data?.approved },
    { key: 'published', label: t('dashboard.admin.publishedClients'), value: data?.published },
    {
      key: 'unpublished',
      label: t('dashboard.admin.liveWithUnpublished'),
      value: data?.liveWithUnpublishedChanges,
      hint: t('dashboard.admin.liveWithUnpublishedHint'),
    },
    {
      key: 'packages',
      label: t('dashboard.admin.activePackages'),
      value: data?.activePackages,
      hint: t('dashboard.admin.activePackagesHint'),
    },
    {
      key: 'currencies',
      label: t('dashboard.admin.pricedCurrencies'),
      value: data?.pricedCurrencies,
      hint: t('dashboard.admin.pricedCurrenciesHint'),
    },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <div>
        <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
          {t('dashboard.admin.title')}
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
          {t('dashboard.admin.subtitle')} {t('dashboard.admin.kpiScope')}
        </Typography.Paragraph>
      </div>

      <Row gutter={[16, 16]}>
        {tiles.map((tile) => (
          <Col key={tile.key} xs={24} sm={12} lg={8} xxl={6}>
            <KpiTile
              label={tile.label}
              value={tile.value}
              hint={tile.hint}
              loading={reportLoading}
              error={reportError}
              onRetry={retryReport}
            />
          </Col>
        ))}
      </Row>

      <Row gutter={[16, 16]}>
        <Col xs={24} xl={12}>
          <BreakdownCard data={data} loading={reportLoading} error={reportError} onRetry={retryReport} />
        </Col>
        <Col xs={24} xl={12}>
          <PendingCard data={data} loading={reportLoading} error={reportError} onRetry={retryReport} />
        </Col>
      </Row>

      <Row gutter={[16, 16]}>
        <Col xs={24} xxl={14}>
          <ClientsTable query={clients} />
        </Col>
        <Col xs={24} xxl={10}>
          <ActivityFeed query={activity} />
        </Col>
      </Row>

      <QuickActionsCard />
    </Space>
  );
}
