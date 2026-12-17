import {
  Alert,
  Button,
  Card,
  Collapse,
  Descriptions,
  Input,
  Modal,
  Space,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { Field } from '@/components/Field';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useApproveOnboarding,
  useBindCaseflow,
  useClientConfiguration,
  useClientOnboarding,
  useClientOnboardingHistory,
  usePublishOnboarding,
  useRejectOnboarding,
  useSubmitOnboarding,
} from '@/modules/clients/hooks';
import { WorkflowComposer } from '@/modules/clients/components/WorkflowComposer';
import { WorkflowLookup, type WorkflowChoice } from '@/modules/clients/components/WorkflowLookup';
import { PublicationPanel } from '@/modules/clients/tabs/PublicationPanel';
import { ReviewPanel } from '@/modules/clients/tabs/ReviewPanel';
import type { ClientApproval } from '@/types/api';

function formatWhen(iso?: string | null): string {
  return iso ? dayjs(iso).format('YYYY-MM-DD HH:mm') : '—';
}

/**
 * FR-CL-06 — the onboarding ladder. The status tag and the configuration version are always rendered
 * together (a configuration edit bumps the version and drops the record back to Draft). Each step is
 * its own permission: submit (`clients.onboarding.submit`), approve/reject (`clients.review`) and
 * publish (`clients.publish`).
 */
export function OnboardingTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canSubmit = useCan('clients.onboarding.submit');
  const canReview = useCan('clients.review');
  const canPublish = useCan('clients.publish');
  const canBind = useCan('clients.caseflow');

  const onboarding = useClientOnboarding(clientId);
  const history = useClientOnboardingHistory(clientId);
  const configuration = useClientConfiguration(clientId, false);

  const submit = useSubmitOnboarding(clientId);
  const approve = useApproveOnboarding(clientId);
  const reject = useRejectOnboarding(clientId);
  const publish = usePublishOnboarding(clientId);
  const bind = useBindCaseflow(clientId);

  const [success, setSuccess] = useState<string | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  const [rejectOpen, setRejectOpen] = useState(false);
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string | null>(null);
  const [bindOpen, setBindOpen] = useState(false);
  const [bindFailure, setBindFailure] = useState<string | null>(null);
  const [binding, setBinding] = useState<WorkflowChoice | null>(null);

  const data = onboarding.data;
  const status = data?.onboardingStatus ?? '';
  const caseflow = configuration.data?.caseflow ?? null;

  const runAction = async (action: () => Promise<unknown>) => {
    setSuccess(null);
    setFailure(null);
    try {
      await action();
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleReject = async () => {
    if (reason.trim().length === 0) {
      setReasonError(t('clients.onboarding.rejectReasonRequired'));
      return;
    }
    setReasonError(null);
    setSuccess(null);
    setFailure(null);
    try {
      await reject.mutateAsync(reason.trim());
      setRejectOpen(false);
      setReason('');
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleBind = async (choice: WorkflowChoice) => {
    setBindFailure(null);
    try {
      await bind.mutateAsync({ definitionId: choice.definitionId, version: choice.version });
      setBindOpen(false);
      setBinding(null);
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setBindFailure(queryErrorText(error, t));
    }
  };

  const historyColumns: ColumnsType<ClientApproval> = [
    {
      title: t('clients.audit.columnAction'),
      key: 'action',
      render: (_value, record) => record.action,
    },
    {
      title: t('clients.onboarding.configurationVersion'),
      dataIndex: 'configurationVersion',
      key: 'configurationVersion',
      render: (value: number) => `v${value}`,
    },
    { title: t('clients.onboarding.rejectReason'), dataIndex: 'reason', key: 'reason', render: (value?: string | null) => value || '—' },
    { title: t('clients.audit.columnActor'), dataIndex: 'actorName', key: 'actorName' },
    {
      title: t('clients.audit.columnOccurred'),
      dataIndex: 'occurredAt',
      key: 'occurredAt',
      render: (value: string) => formatWhen(value),
    },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card size="small" title={t('clients.onboarding.title')} loading={onboarding.isPending}>
        <Typography.Paragraph type="secondary">{t('clients.onboarding.subtitle')}</Typography.Paragraph>

        {onboarding.isError ? (
          <Alert type="error" showIcon message={queryErrorText(onboarding.error, t)} />
        ) : data ? (
          <>
            <Space wrap size="small" align="center">
              <StatusTag kind="onboarding" value={data.onboardingStatus} />
              <Tag>
                {t('clients.workspace.configurationVersion', { version: data.configurationVersion })}
              </Tag>
              <Tag>
                {t('clients.onboarding.publishedVersion')}: v{data.publishedVersion}
              </Tag>
              {data.hasUnpublishedChanges ? (
                <Tag color="gold">{t('clients.onboarding.unpublishedChanges')}</Tag>
              ) : (
                <Tag color="green">{t('clients.onboarding.noUnpublishedChanges')}</Tag>
              )}
            </Space>

            <Descriptions size="small" column={2} style={{ marginTop: 12 }}>
              <Descriptions.Item label={t('clients.onboarding.submittedAt')}>
                {formatWhen(data.submittedAt)}
              </Descriptions.Item>
              <Descriptions.Item label={t('clients.onboarding.approvedAt')}>
                {formatWhen(data.approvedAt)}
              </Descriptions.Item>
              <Descriptions.Item label={t('clients.onboarding.rejectedAt')}>
                {formatWhen(data.rejectedAt)}
              </Descriptions.Item>
              <Descriptions.Item label={t('clients.onboarding.publishedAt')}>
                {formatWhen(data.publishedAt)}
              </Descriptions.Item>
              {data.rejectionReason ? (
                <Descriptions.Item label={t('clients.onboarding.rejectionReason')} span={2}>
                  {data.rejectionReason}
                </Descriptions.Item>
              ) : null}
            </Descriptions>

            <Space wrap size="small" style={{ marginTop: 12 }}>
              {canSubmit ? (
                <Button
                  type="primary"
                  disabled={!(status === 'Draft' || status === 'Rejected')}
                  loading={submit.isPending}
                  onClick={() => void runAction(() => submit.mutateAsync())}
                >
                  {t('clients.onboarding.submit')}
                </Button>
              ) : null}
              {canReview ? (
                <>
                  <Button
                    disabled={status !== 'Submitted'}
                    loading={approve.isPending}
                    onClick={() => void runAction(() => approve.mutateAsync())}
                  >
                    {t('clients.onboarding.approve')}
                  </Button>
                  <Button danger disabled={status !== 'Submitted'} onClick={() => setRejectOpen(true)}>
                    {t('clients.onboarding.reject')}
                  </Button>
                </>
              ) : null}
              {canPublish ? (
                <Button
                  type="primary"
                  disabled={status !== 'Approved'}
                  loading={publish.isPending}
                  onClick={() => void runAction(() => publish.mutateAsync())}
                >
                  {t('clients.onboarding.publish')}
                </Button>
              ) : null}
            </Space>

            <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginTop: 8, marginBottom: 0 }}>
              {t('clients.onboarding.submitHint', { version: data.configurationVersion })}
            </Typography.Paragraph>

            {success ? (
              <Alert type="success" showIcon message={success} style={{ marginTop: 12 }} />
            ) : null}
            {failure ? <Alert type="error" showIcon message={failure} style={{ marginTop: 12 }} /> : null}
          </>
        ) : null}
      </Card>

      <Card
        size="small"
        title={t('clients.onboarding.boundWorkflow')}
        extra={
          canBind ? (
            <Button size="small" onClick={() => setBindOpen(true)}>
              {t('clients.onboarding.bind')}
            </Button>
          ) : undefined
        }
      >
        {caseflow ? (
          <Space direction="vertical" size={4}>
            <div>
              <Typography.Text strong>{t('clients.onboarding.definition')}: </Typography.Text>
              {caseflow.definitionId}
            </div>
            <Space wrap size="small" align="center">
              <Typography.Text strong>{t('clients.onboarding.version')}: </Typography.Text>
              <span>v{caseflow.version}</span>
              <StatusTag kind="configuration" value={caseflow.status} />
              {caseflow.updateAvailable ? (
                <Tag color="gold">
                  {t('clients.onboarding.updateAvailable', { latest: caseflow.latestVersion })}
                </Tag>
              ) : null}
            </Space>
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {caseflow.description}
            </Typography.Paragraph>
          </Space>
        ) : (
          <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
            {t('clients.overview.noWorkflow')}
          </Typography.Paragraph>
        )}
      </Card>

      <ReviewPanel clientId={clientId} />

      <Card size="small" title={t('clients.onboarding.history')}>
        <DataTable<ClientApproval>
          rowKey="id"
          loading={history.isPending}
          error={history.isError ? queryErrorText(history.error, t) : undefined}
          onRetry={() => {
            void history.refetch();
          }}
          columns={historyColumns}
          dataSource={history.data ?? []}
          emptyText={t('clients.onboarding.historyEmpty')}
        />
      </Card>

      <PublicationPanel clientId={clientId} />

      <Modal
        open={rejectOpen}
        title={t('clients.onboarding.rejectTitle')}
        okText={t('clients.onboarding.reject')}
        okButtonProps={{ danger: true, loading: reject.isPending }}
        onOk={() => void handleReject()}
        onCancel={() => setRejectOpen(false)}
        destroyOnClose
      >
        <Field
          label={t('clients.onboarding.rejectReason')}
          htmlFor="reject-reason"
          error={reasonError ?? undefined}
        >
          <Input.TextArea
            id="reject-reason"
            rows={3}
            value={reason}
            onChange={(event) => setReason(event.target.value)}
            placeholder={t('clients.onboarding.rejectPlaceholder')}
          />
        </Field>
      </Modal>

      <Modal
        open={bindOpen}
        title={t('clients.onboarding.bindTitle')}
        footer={null}
        width={960}
        onCancel={() => setBindOpen(false)}
        destroyOnClose
      >
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          {bindFailure ? <Alert type="error" showIcon message={bindFailure} /> : null}
          <WorkflowLookup
            compact
            selected={binding}
            onSelect={(choice) => {
              setBinding(choice);
              void handleBind(choice);
            }}
          />
          <Collapse
            items={[
              {
                key: 'composer',
                label: t('clients.workflow.composerTitle'),
                children: <WorkflowComposer />,
              },
            ]}
          />
        </Space>
      </Modal>
    </Space>
  );
}
