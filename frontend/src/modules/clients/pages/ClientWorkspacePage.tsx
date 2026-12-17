import { Alert, Button, Card, Popconfirm, Select, Skeleton, Space, Tabs, Tag } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useCan } from '@/app/permissions';
import { ErrorState } from '@/components/ErrorState';
import { PageHeader } from '@/components/PageHeader';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useActivateClient,
  useAssignKam,
  useClient,
  useClientOnboarding,
  useDeactivateClient,
  useKamCandidates,
} from '@/modules/clients/hooks';
import { AuditTab } from '@/modules/clients/tabs/AuditTab';
import { BasicInfoTab } from '@/modules/clients/tabs/BasicInfoTab';
import { ChecksTab } from '@/modules/clients/tabs/ChecksTab';
import { OnboardingTab } from '@/modules/clients/tabs/OnboardingTab';
import { OverviewTab } from '@/modules/clients/tabs/OverviewTab';
import { PackagesTab } from '@/modules/clients/tabs/PackagesTab';
import { PersonalDataTab } from '@/modules/clients/tabs/PersonalDataTab';
import { PricingTab } from '@/modules/clients/tabs/PricingTab';

const TAB_KEYS = [
  'overview',
  'basic',
  'onboarding',
  'packages',
  'pricing',
  'personal-data',
  'checks',
  'audit',
] as const;

type TabKey = (typeof TAB_KEYS)[number];

function isTabKey(value: string | null): value is TabKey {
  return value !== null && (TAB_KEYS as readonly string[]).includes(value);
}

/**
 * FR-CL-03 … FR-CL-18 — `/clients/:clientId`. The 8-tab client workspace: overview counters, basic
 * information, onboarding & workflow, packages, pricing, personal data, checks and the client audit
 * trail. The active tab lives in `?tab=` so a deep link and a test can address one tab directly.
 */
export function ClientWorkspacePage() {
  const { t } = useTranslation();
  const { clientId = '' } = useParams<{ clientId: string }>();
  const [searchParams, setSearchParams] = useSearchParams();

  const canKam = useCan('clients.kam');
  const canDeactivate = useCan('clients.deactivate');

  const client = useClient(clientId);
  const onboarding = useClientOnboarding(clientId);
  const kams = useKamCandidates();
  const assignKam = useAssignKam(clientId);
  const activate = useActivateClient(clientId);
  const deactivate = useDeactivateClient(clientId);

  const [kamChoice, setKamChoice] = useState<string | null | undefined>(undefined);
  const [actionFailure, setActionFailure] = useState<string | null>(null);

  const tabParam = searchParams.get('tab');
  const activeTab: TabKey = isTabKey(tabParam) ? tabParam : 'overview';

  const handleTabChange = (key: string) => {
    const next = new URLSearchParams(searchParams);
    next.set('tab', key);
    setSearchParams(next, { replace: true });
  };

  const runAction = async (action: () => Promise<unknown>) => {
    setActionFailure(null);
    try {
      await action();
    } catch (error) {
      setActionFailure(queryErrorText(error, t));
    }
  };

  if (client.isPending) return <Skeleton active paragraph={{ rows: 8 }} />;

  if (client.isError) {
    return (
      <Space direction="vertical" size="large" style={{ width: '100%' }}>
        <ErrorState
          message={queryErrorText(client.error, t)}
          onRetry={() => {
            void client.refetch();
          }}
        />
        <Link to="/clients">{t('clients.workspace.backToList')}</Link>
      </Space>
    );
  }

  const record = client.data;
  if (!record) {
    return (
      <Card>
        <Space direction="vertical">
          <span>{t('clients.workspace.notFound')}</span>
          <Link to="/clients">{t('clients.workspace.backToList')}</Link>
        </Space>
      </Card>
    );
  }

  const onboardingData = onboarding.data;
  const kamValue = kamChoice === undefined ? (record.kamAgentId ?? null) : kamChoice;

  const tabItems = [
    { key: 'overview', label: t('clients.workspace.tabs.overview'), children: <OverviewTab clientId={clientId} client={record} /> },
    { key: 'basic', label: t('clients.workspace.tabs.basic'), children: <BasicInfoTab clientId={clientId} client={record} /> },
    { key: 'onboarding', label: t('clients.workspace.tabs.onboarding'), children: <OnboardingTab clientId={clientId} /> },
    { key: 'packages', label: t('clients.workspace.tabs.packages'), children: <PackagesTab clientId={clientId} /> },
    { key: 'pricing', label: t('clients.workspace.tabs.pricing'), children: <PricingTab clientId={clientId} /> },
    { key: 'personal-data', label: t('clients.workspace.tabs.personalData'), children: <PersonalDataTab clientId={clientId} /> },
    { key: 'checks', label: t('clients.workspace.tabs.checks'), children: <ChecksTab clientId={clientId} /> },
    { key: 'audit', label: t('clients.workspace.tabs.audit'), children: <AuditTab clientId={clientId} /> },
  ];
  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <PageHeader
        title={`${record.clientCode} — ${record.clientNameEn}`}
        subtitle={record.clientAddressEn || undefined}
        note={
          <Space wrap size="small" align="center">
            <StatusTag kind="client" value={record.status} />
            <StatusTag kind="onboarding" value={onboardingData?.onboardingStatus} />
            {onboardingData ? (
              <Tag>
                {t('clients.workspace.configurationVersion', {
                  version: onboardingData.configurationVersion,
                })}
              </Tag>
            ) : null}
          </Space>
        }
        extra={
          <Space wrap size="small" align="center">
            {canKam ? (
              <>
                <Select
                  allowClear
                  showSearch
                  optionFilterProp="label"
                  value={kamValue ?? undefined}
                  onChange={(value) => setKamChoice(value ?? null)}
                  placeholder={t('clients.workspace.kam')}
                  aria-label={t('clients.workspace.kam')}
                  style={{ width: 220 }}
                  options={(kams.data?.items ?? []).map((item) => ({
                    value: item.agentId,
                    label: item.fullName,
                  }))}
                />
                <Button
                  loading={assignKam.isPending}
                  disabled={kamValue === (record.kamAgentId ?? null)}
                  onClick={() => void runAction(() => assignKam.mutateAsync(kamValue ?? null))}
                >
                  {t('clients.workspace.assign')}
                </Button>
              </>
            ) : null}
            {canDeactivate ? (
              record.status === 'Active' ? (
                <Popconfirm
                  title={t('clients.workspace.deactivateConfirm', { code: record.clientCode })}
                  onConfirm={() => void runAction(() => deactivate.mutateAsync())}
                >
                  <Button danger loading={deactivate.isPending}>
                    {t('clients.workspace.deactivate')}
                  </Button>
                </Popconfirm>
              ) : (
                <Button loading={activate.isPending} onClick={() => void runAction(() => activate.mutateAsync())}>
                  {t('clients.workspace.activate')}
                </Button>
              )
            ) : null}
          </Space>
        }
      />

      {actionFailure ? <Alert type="error" showIcon message={actionFailure} /> : null}

      <Tabs activeKey={activeTab} onChange={handleTabChange} items={tabItems} />
    </Space>
  );
}
