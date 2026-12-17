import { Alert, Button, Card, Input, Modal, Popconfirm, Select, Space, Switch, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { Field } from '@/components/Field';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useAddPersonalData,
  useClientPersonalData,
  useRetirePersonalData,
  useUpdatePersonalData,
} from '@/modules/clients/hooks';
import type { ClientPersonalDataField } from '@/types/api';

const FIELD_TYPES = ['Text', 'Number', 'Date', 'Email', 'Phone'] as const;

/**
 * FR-CL-09 — personal-data fields pinned to this client's cases. Adding and editing write a new
 * version; retiring is the delete. Both are `personaldata.write`.
 */
export function PersonalDataTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canWrite = useCan('personaldata.write');

  const [includeRetired, setIncludeRetired] = useState(false);
  const fields = useClientPersonalData(clientId, includeRetired);
  const add = useAddPersonalData(clientId);
  const update = useUpdatePersonalData(clientId);
  const retire = useRetirePersonalData(clientId);

  const [open, setOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [fieldCode, setFieldCode] = useState('');
  const [labelEn, setLabelEn] = useState('');
  const [labelAr, setLabelAr] = useState('');
  const [fieldType, setFieldType] = useState<string>('Text');
  const [isRequired, setIsRequired] = useState(true);
  const [formError, setFormError] = useState<string | null>(null);
  const [failure, setFailure] = useState<string | null>(null);

  const typeLabel = (value: string) => {
    const key = `clients.personalData.type${value}`;
    return t(key, { defaultValue: value });
  };

  const openAdd = () => {
    setEditingId(null);
    setFieldCode('');
    setLabelEn('');
    setLabelAr('');
    setFieldType('Text');
    setIsRequired(true);
    setFormError(null);
    setOpen(true);
  };

  const openEdit = (record: ClientPersonalDataField) => {
    setEditingId(record.id);
    setFieldCode(record.fieldCode);
    setLabelEn(record.labelEn);
    setLabelAr(record.labelAr ?? '');
    setFieldType(record.fieldType);
    setIsRequired(record.isRequired);
    setFormError(null);
    setOpen(true);
  };

  const handleSave = async () => {
    setFormError(null);
    if (labelEn.trim().length === 0 || (editingId === null && fieldCode.trim().length === 0)) {
      setFormError(t('clients.personalData.codeRequired'));
      return;
    }

    try {
      if (editingId) {
        await update.mutateAsync({
          fieldId: editingId,
          body: {
            labelEn: labelEn.trim(),
            labelAr: labelAr.trim() || null,
            fieldType,
            isRequired,
          },
        });
      } else {
        await add.mutateAsync({
          fieldCode: fieldCode.trim(),
          labelEn: labelEn.trim(),
          labelAr: labelAr.trim() || null,
          fieldType,
          isRequired,
        });
      }
      setOpen(false);
    } catch (error) {
      setFormError(queryErrorText(error, t));
    }
  };

  const handleRetire = async (fieldId: string) => {
    setFailure(null);
    try {
      await retire.mutateAsync(fieldId);
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const columns: ColumnsType<ClientPersonalDataField> = [
    { title: t('clients.personalData.columnFieldCode'), dataIndex: 'fieldCode', key: 'fieldCode' },
    { title: t('clients.personalData.columnLabelEn'), dataIndex: 'labelEn', key: 'labelEn' },
    {
      title: t('clients.personalData.columnLabelAr'),
      dataIndex: 'labelAr',
      key: 'labelAr',
      render: (value?: string | null) => value || '—',
    },
    {
      title: t('clients.personalData.columnFieldType'),
      dataIndex: 'fieldType',
      key: 'fieldType',
      render: (value: string) => typeLabel(value),
    },
    {
      title: t('clients.personalData.columnRequired'),
      dataIndex: 'isRequired',
      key: 'isRequired',
      render: (value: boolean) =>
        value ? t('clients.personalData.required') : t('clients.personalData.optional'),
    },
    {
      title: t('clients.personalData.columnVersion'),
      dataIndex: 'version',
      key: 'version',
      render: (value: number) => `v${value}`,
    },
    {
      title: t('clients.personalData.columnStatus'),
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusTag kind="configuration" value={value} />,
    },
  ];

  if (canWrite) {
    columns.push({
      title: t('clients.personalData.edit'),
      key: 'actions',
      render: (_value, record) => (
        <Space size="small">
          <Button size="small" onClick={() => openEdit(record)}>
            {t('clients.personalData.edit')}
          </Button>
          <Popconfirm
            title={t('clients.personalData.retireConfirm', { code: record.fieldCode })}
            onConfirm={() => void handleRetire(record.id)}
          >
            <Button size="small" danger>
              {t('clients.personalData.retire')}
            </Button>
          </Popconfirm>
        </Space>
      ),
    });
  }

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card
        size="small"
        title={t('clients.personalData.title')}
        extra={
          canWrite ? (
            <Button size="small" type="primary" onClick={openAdd}>
              {t('clients.personalData.add')}
            </Button>
          ) : undefined
        }
      >
        <Typography.Paragraph type="secondary">{t('clients.personalData.subtitle')}</Typography.Paragraph>

        <Space size="small" style={{ marginBottom: 12 }}>
          <Switch checked={includeRetired} onChange={setIncludeRetired} />
          <span>{t('clients.personalData.includeRetired')}</span>
        </Space>

        {failure ? <Alert type="error" showIcon message={failure} style={{ marginBottom: 12 }} /> : null}

        <DataTable<ClientPersonalDataField>
          rowKey="id"
          loading={fields.isPending}
          error={fields.isError ? queryErrorText(fields.error, t) : undefined}
          onRetry={() => {
            void fields.refetch();
          }}
          columns={columns}
          dataSource={fields.data ?? []}
          emptyText={t('clients.personalData.empty')}
        />
      </Card>

      <Modal
        open={open}
        title={editingId ? t('clients.personalData.editTitle', { code: fieldCode }) : t('clients.personalData.addTitle')}
        okText={t('clients.personalData.save')}
        okButtonProps={{ loading: add.isPending || update.isPending }}
        onOk={() => void handleSave()}
        onCancel={() => setOpen(false)}
        destroyOnClose
      >
        <Space direction="vertical" size="middle" style={{ width: '100%', marginTop: 12 }}>
          <Field label={t('clients.personalData.fieldCode')} htmlFor="pd-code">
            <Input
              id="pd-code"
              value={fieldCode}
              disabled={editingId !== null}
              onChange={(event) => setFieldCode(event.target.value)}
              style={{ width: 220 }}
            />
          </Field>
          <Field label={t('clients.personalData.labelEn')} htmlFor="pd-label-en">
            <Input
              id="pd-label-en"
              value={labelEn}
              onChange={(event) => setLabelEn(event.target.value)}
              style={{ width: 320 }}
            />
          </Field>
          <Field label={t('clients.personalData.labelAr')} htmlFor="pd-label-ar">
            <Input
              id="pd-label-ar"
              value={labelAr}
              onChange={(event) => setLabelAr(event.target.value)}
              style={{ width: 320 }}
            />
          </Field>
          <Space wrap size="middle" align="end">
            <Field label={t('clients.personalData.fieldType')} htmlFor="pd-type">
              <Select
                id="pd-type"
                value={fieldType}
                onChange={setFieldType}
                style={{ width: 160 }}
                options={FIELD_TYPES.map((value) => ({ value, label: typeLabel(value) }))}
              />
            </Field>
            <Space size="small">
              <span>{t('clients.personalData.required')}</span>
              <Switch checked={isRequired} onChange={setIsRequired} />
            </Space>
          </Space>
          {formError ? <Alert type="error" showIcon message={formError} /> : null}
        </Space>
      </Modal>
    </Space>
  );
}
