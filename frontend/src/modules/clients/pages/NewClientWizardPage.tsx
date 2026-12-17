import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Collapse, Input, Select, Space, Steps, Typography } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { useCan } from '@/app/permissions';
import { Field } from '@/components/Field';
import { PageHeader } from '@/components/PageHeader';
import { queryErrorText } from '@/components/queryHelpers';
import { WorkflowComposer } from '@/modules/clients/components/WorkflowComposer';
import { WorkflowLookup, type WorkflowChoice } from '@/modules/clients/components/WorkflowLookup';
import { useCheckDefinitions, useKamCandidates } from '@/modules/clients/hooks';
import { clientsApi, type CreateClientBody } from '@/services/clientsApi';

const CODE_PATTERN = /^[A-Za-z0-9-]{2,40}$/;

interface CreatedResult {
  id: string;
  code: string;
  version: number;
  submitted: boolean;
}

/**
 * FR-CL-02 — `/clients/new`. The five-step wizard: basic information, workflow (lookup or create),
 * check pick, review, then save draft or save-and-submit. Creating the master, binding a workflow
 * and adopting checks are separate host routes, so the wizard calls each in order and only reports
 * success once every chosen step has landed.
 */
export function NewClientWizardPage() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const canKam = useCan('clients.kam');
  const canSubmit = useCan('clients.onboarding.submit');
  const canAdoptCheck = useCan('checks.write');

  const kams = useKamCandidates();
  const catalogue = useCheckDefinitions({ status: 'Published' });

  const createClient = useMutation({
    mutationFn: async (body: CreateClientBody) => (await clientsApi.create(body)).data,
  });

  const [step, setStep] = useState(0);
  const [code, setCode] = useState('');
  const [nameEn, setNameEn] = useState('');
  const [nameAr, setNameAr] = useState('');
  const [addressEn, setAddressEn] = useState('');
  const [addressAr, setAddressAr] = useState('');
  const [kam, setKam] = useState<string | undefined>(undefined);
  const [choice, setChoice] = useState<WorkflowChoice | null>(null);
  const [checkIds, setCheckIds] = useState<string[]>([]);
  const [formError, setFormError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<CreatedResult | null>(null);

  const basicError = (): string | null => {
    if (code.trim().length === 0) {
      return t('clients.wizard.required', { field: t('clients.wizard.code') });
    }
    if (!CODE_PATTERN.test(code.trim())) return t('clients.wizard.codeFormat');
    if (nameEn.trim().length === 0) {
      return t('clients.wizard.required', { field: t('clients.wizard.nameEn') });
    }
    if (addressEn.trim().length === 0) {
      return t('clients.wizard.required', { field: t('clients.wizard.addressEn') });
    }
    return null;
  };

  const goNext = () => {
    if (step === 0) {
      const error = basicError();
      setFormError(error);
      if (error) return;
    }
    setFormError(null);
    setStep((current) => Math.min(current + 1, 4));
  };

  const goBack = () => {
    setFormError(null);
    setStep((current) => Math.max(current - 1, 0));
  };

  const selectedChecks = (catalogue.data?.items ?? []).filter((item) => checkIds.includes(item.id));

  const handleCreate = async (andSubmit: boolean) => {
    setBusy(true);
    setFormError(null);

    try {
      const created = await createClient.mutateAsync({
        clientCode: code.trim(),
        clientNameEn: nameEn.trim(),
        clientNameAr: nameAr.trim() || null,
        clientAddressEn: addressEn.trim(),
        clientAddressAr: addressAr.trim() || null,
        kamAgentId: kam ?? null,
      });

      if (choice) {
        await clientsApi.bindCaseflow(created.id, choice.definitionId, choice.version);
      }

      for (const item of selectedChecks) {
        await clientsApi.adoptCheck(created.id, item.id, item.currentVersion);
      }

      let version = 1;
      if (andSubmit && canSubmit) {
        const onboarding = (await clientsApi.submitOnboarding(created.id)).data;
        version = onboarding.configurationVersion;
      }

      void queryClient.invalidateQueries({ queryKey: ['clients'] });
      setResult({ id: created.id, code: created.clientCode, version, submitted: andSubmit && canSubmit });
      setStep(4);
    } catch (error) {
      setFormError(queryErrorText(error, t));
    } finally {
      setBusy(false);
    }
  };

  const stepItems = [
    { title: t('clients.wizard.stepBasic') },
    { title: t('clients.wizard.stepWorkflow') },
    { title: t('clients.wizard.stepChecks') },
    { title: t('clients.wizard.stepReview') },
    { title: t('clients.wizard.stepSave') },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <PageHeader title={t('clients.wizard.title')} subtitle={t('clients.wizard.subtitle')} />
      <Steps current={step} items={stepItems} size="small" />

      {formError ? <Alert type="error" showIcon message={formError} /> : null}

      {step === 0 ? (
        <Card size="small">
          <Space wrap size="middle" align="start">
            <Field label={t('clients.wizard.code')} htmlFor="wiz-code" hint={t('clients.wizard.codeHint')}>
              <Input
                id="wiz-code"
                value={code}
                onChange={(event) => setCode(event.target.value)}
                style={{ width: 200 }}
              />
            </Field>
            <Field label={t('clients.wizard.nameEn')} htmlFor="wiz-name-en">
              <Input
                id="wiz-name-en"
                value={nameEn}
                onChange={(event) => setNameEn(event.target.value)}
                style={{ width: 260 }}
              />
            </Field>
            <Field label={t('clients.wizard.nameAr')} htmlFor="wiz-name-ar">
              <Input
                id="wiz-name-ar"
                value={nameAr}
                onChange={(event) => setNameAr(event.target.value)}
                style={{ width: 260 }}
              />
            </Field>
          </Space>

          <Space wrap size="middle" align="start" style={{ marginTop: 12 }}>
            <Field label={t('clients.wizard.addressEn')} htmlFor="wiz-address-en">
              <Input
                id="wiz-address-en"
                value={addressEn}
                onChange={(event) => setAddressEn(event.target.value)}
                style={{ width: 340 }}
              />
            </Field>
            <Field label={t('clients.wizard.addressAr')} htmlFor="wiz-address-ar">
              <Input
                id="wiz-address-ar"
                value={addressAr}
                onChange={(event) => setAddressAr(event.target.value)}
                style={{ width: 340 }}
              />
            </Field>
            {canKam ? (
              <Field label={t('clients.wizard.kam')} htmlFor="wiz-kam">
                <Select
                  id="wiz-kam"
                  allowClear
                  showSearch
                  optionFilterProp="label"
                  value={kam}
                  onChange={setKam}
                  placeholder={t('clients.wizard.kamNone')}
                  style={{ width: 220 }}
                  options={(kams.data?.items ?? []).map((item) => ({
                    value: item.agentId,
                    label: item.fullName,
                  }))}
                />
              </Field>
            ) : null}
          </Space>
        </Card>
      ) : null}

      {step === 1 ? (
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
            {t('clients.wizard.workflowHint')}
          </Typography.Paragraph>
          <WorkflowLookup compact selected={choice} onSelect={setChoice} />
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
      ) : null}

      {step === 2 ? (
        <Card size="small">
          <Typography.Paragraph type="secondary">{t('clients.wizard.checksHint')}</Typography.Paragraph>
          {canAdoptCheck ? (
            <Select
              mode="multiple"
              allowClear
              showSearch
              optionFilterProp="label"
              value={checkIds}
              onChange={setCheckIds}
              placeholder={t('clients.checks.select')}
              style={{ width: '100%', maxWidth: 560 }}
              options={(catalogue.data?.items ?? []).map((item) => ({
                value: item.id,
                label: `${item.checkCode} — ${item.checkNameEn}`,
              }))}
            />
          ) : (
            <Alert type="info" showIcon message={t('common.notAvailableForRole')} />
          )}
        </Card>
      ) : null}

      {step === 3 ? (
        <Card size="small">
          <Typography.Paragraph type="secondary">{t('clients.wizard.reviewHint')}</Typography.Paragraph>
          <Space direction="vertical" size={4}>
            <div>
              <strong>{t('clients.wizard.code')}: </strong>
              {code}
            </div>
            <div>
              <strong>{t('clients.wizard.nameEn')}: </strong>
              {nameEn}
              {nameAr ? ` / ${nameAr}` : ''}
            </div>
            <div>
              <strong>{t('clients.wizard.addressEn')}: </strong>
              {addressEn}
            </div>
            <div>
              <strong>{t('clients.wizard.stepWorkflow')}: </strong>
              {choice ? `${choice.workflowName} v${choice.version}` : t('clients.wizard.noWorkflow')}
            </div>
            <div>
              <strong>{t('clients.wizard.stepChecks')}: </strong>
              {selectedChecks.length > 0
                ? selectedChecks.map((item) => item.checkCode).join(', ')
                : t('clients.wizard.noChecks')}
            </div>
          </Space>
        </Card>
      ) : null}

      {step === 4 && result ? (
        <Card size="small" title={t('clients.wizard.doneTitle')}>
          <Alert
            type="success"
            showIcon
            message={
              result.submitted
                ? t('clients.wizard.submittedBody', { code: result.code, version: result.version })
                : t('clients.wizard.doneBody', { code: result.code, version: result.version })
            }
          />
          <div style={{ marginTop: 12 }}>
            <Link to={`/clients/${result.id}`}>
              <Button type="primary">{t('clients.wizard.openWorkspace')}</Button>
            </Link>
          </div>
        </Card>
      ) : null}

      {step < 4 ? (
        <Space wrap>
          {step > 0 ? <Button onClick={goBack}>{t('clients.wizard.back')}</Button> : null}
          {step < 3 ? (
            <Button type="primary" onClick={goNext}>
              {t('clients.wizard.next')}
            </Button>
          ) : null}
          {step === 3 ? (
            <>
              <Button loading={busy} onClick={() => void handleCreate(false)}>
                {t('clients.wizard.saveDraft')}
              </Button>
              {canSubmit ? (
                <Button type="primary" loading={busy} onClick={() => void handleCreate(true)}>
                  {t('clients.wizard.saveAndSubmit')}
                </Button>
              ) : null}
            </>
          ) : null}
        </Space>
      ) : null}
    </Space>
  );
}
