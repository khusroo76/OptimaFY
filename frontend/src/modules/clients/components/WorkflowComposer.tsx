import { Alert, Button, Card, Input, Space, Typography } from 'antd';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { Field } from '@/components/Field';
import { GapTag } from '@/components/GapTag';
import { queryErrorText } from '@/components/queryHelpers';
import { useCreateWorkflowDefinition, usePublishWorkflowVersion } from '@/modules/clients/hooks';
import {
  starterWorkflowJson,
  validateWorkflowJson,
  type WorkflowIssue,
} from '@/modules/clients/workflowRules';
import type { WorkflowVersionDetail } from '@/types/api';

interface WorkflowComposerProps {
  /** An existing definition to append a version to; absent = create a draft header first. */
  definitionId?: string;
  onPublished?: (detail: WorkflowVersionDetail) => void;
}

/**
 * FR-CL-13 — the workflow composer. There is no visual ELSA designer (gap B2), so the author edits
 * the JSON body directly or loads the starter template; the body is checked against the host's
 * authoring rules (`workflowRules.ts`) before the request leaves the browser.
 */
export function WorkflowComposer({ definitionId, onPublished }: WorkflowComposerProps) {
  const { t } = useTranslation();
  const canWrite = useCan('workflows.write');
  const createDraft = useCreateWorkflowDefinition();
  const publishVersion = usePublishWorkflowVersion();

  const [newId, setNewId] = useState('');
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [json, setJson] = useState('');
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);

  const check = useMemo(() => validateWorkflowJson(json), [json]);

  const issueText = (issue: WorkflowIssue) =>
    t(`clients.workflow.issues.${issue.code}`, {
      index: issue.index,
      value: issue.value,
      detail: issue.detail ?? '',
    });

  const handlePublish = async () => {
    const targetId = (definitionId ?? newId).trim();

    if (!definitionId && (targetId.length === 0 || name.trim().length === 0)) {
      setFailure(t('clients.workflow.definitionRequired'));
      return;
    }
    if (!check.ok) return;

    setBusy(true);
    setFailure(null);
    try {
      if (!definitionId) {
        await createDraft.mutateAsync({
          definitionId: targetId,
          workflowName: name.trim(),
          description: description.trim() || undefined,
        });
      }
      const detail = await publishVersion.mutateAsync({ definitionId: targetId, workflowJson: json });
      onPublished?.(detail);
    } catch (error) {
      setFailure(queryErrorText(error, t));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Card
      size="small"
      title={t('clients.workflow.composerTitle')}
      extra={<GapTag gap="B2" />}
      style={{ width: '100%' }}
    >
      <Space direction="vertical" size="middle" style={{ width: '100%' }}>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
          {t('clients.workflow.composerSubtitle')} {t('clients.workflow.composerGap')}
        </Typography.Paragraph>

        {definitionId ? null : (
          <Space wrap size="middle" align="start">
            <Field label={t('clients.workflow.definitionId')} htmlFor="wf-definition-id">
              <Input
                id="wf-definition-id"
                value={newId}
                onChange={(event) => setNewId(event.target.value)}
                style={{ width: 210 }}
              />
            </Field>
            <Field label={t('clients.workflow.workflowName')} htmlFor="wf-name">
              <Input
                id="wf-name"
                value={name}
                onChange={(event) => setName(event.target.value)}
                style={{ width: 240 }}
              />
            </Field>
            <Field label={t('clients.workflow.description')} htmlFor="wf-description">
              <Input
                id="wf-description"
                value={description}
                onChange={(event) => setDescription(event.target.value)}
                style={{ width: 280 }}
              />
            </Field>
          </Space>
        )}

        <Field label={t('clients.workflow.jsonLabel')} htmlFor="wf-json">
          <Input.TextArea
            id="wf-json"
            value={json}
            onChange={(event) => setJson(event.target.value)}
            rows={14}
            spellCheck={false}
            style={{ fontFamily: 'monospace', fontSize: 12 }}
          />
        </Field>

        <Space wrap>
          <Button size="small" onClick={() => setJson(starterWorkflowJson())}>
            {t('clients.workflow.starter')}
          </Button>
          <Button
            type="primary"
            size="small"
            disabled={!canWrite || !check.ok || busy}
            loading={busy}
            onClick={() => void handlePublish()}
          >
            {t('clients.workflow.publishVersion')}
          </Button>
        </Space>

        {check.ok ? (
          <Alert
            type="success"
            showIcon
            message={t('clients.workflow.valid', { count: check.shape.activityCount })}
            description={t('clients.workflow.shape', {
              types: check.shape.activityTypes.join(', '),
            })}
          />
        ) : json.trim().length === 0 ? null : (
          <Alert
            type="error"
            showIcon
            message={
              <ul style={{ margin: 0, paddingInlineStart: 18 }}>
                {check.issues.map((issue, position) => (
                  <li key={`${issue.code}-${issue.index ?? position}`}>{issueText(issue)}</li>
                ))}
              </ul>
            }
          />
        )}

        {failure ? <Alert type="error" showIcon message={failure} /> : null}
      </Space>
    </Card>
  );
}
