import {
  Alert,
  Button,
  Card,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Select,
  Space,
  Switch,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { Field } from '@/components/Field';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useAdoptPackage,
  useAuthorPackage,
  useCheckPackages,
  useClientPackages,
  useRetirePackage,
} from '@/modules/clients/hooks';
import type { ClientPackageDetail } from '@/types/api';

interface PriceRow {
  currencyCode: string;
  amount: number;
  inclusive: boolean;
}

const EMPTY_PRICE: PriceRow = { currencyCode: '', amount: 0, inclusive: false };

/** FR-CL-07 — the packages a client offers: adopt from the catalogue or author a client-owned one. */
export function PackagesTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canWrite = useCan('packages.write');

  const packages = useClientPackages(clientId);
  const catalogue = useCheckPackages({ status: 'Published' });
  const adopt = useAdoptPackage(clientId);
  const author = useAuthorPackage(clientId);
  const retire = useRetirePackage(clientId);

  const [success, setSuccess] = useState<string | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  const [adoptOpen, setAdoptOpen] = useState(false);
  const [adoptId, setAdoptId] = useState<string | undefined>(undefined);

  const [authorOpen, setAuthorOpen] = useState(false);
  const [code, setCode] = useState('');
  const [nameEn, setNameEn] = useState('');
  const [nameAr, setNameAr] = useState('');
  const [checkCodes, setCheckCodes] = useState('');
  const [priceRows, setPriceRows] = useState<PriceRow[]>([EMPTY_PRICE]);
  const [formError, setFormError] = useState<string | null>(null);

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

  const updateRow = (index: number, patch: Partial<PriceRow>) => {
    setPriceRows((rows) =>
      rows.map((row, position) => (position === index ? { ...row, ...patch } : row)),
    );
  };

  const handleAdopt = async () => {
    if (!adoptId) return;
    const chosen = catalogue.data?.items.find((item) => item.id === adoptId);

    setSuccess(null);
    setFailure(null);
    try {
      await adopt.mutateAsync({ packageDefinitionId: adoptId, version: chosen?.currentVersion });
      setAdoptOpen(false);
      setAdoptId(undefined);
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleAuthor = async () => {
    setFormError(null);
    setSuccess(null);
    setFailure(null);

    const codeList = checkCodes.split(',').map((value) => value.trim()).filter(Boolean);
    const prices = priceRows
      .filter((row) => row.currencyCode.trim().length > 0)
      .map((row) => ({
        currencyCode: row.currencyCode.trim().toUpperCase(),
        amount: row.amount,
        isPriceInclusiveWithTax: row.inclusive,
      }));

    if (code.trim().length === 0 || nameEn.trim().length === 0) {
      setFormError(t('clients.packages.codeRequired'));
      return;
    }
    if (codeList.length === 0) {
      setFormError(t('clients.packages.checkRequired'));
      return;
    }
    if (prices.length === 0) {
      setFormError(t('clients.packages.priceRequired'));
      return;
    }

    try {
      await author.mutateAsync({
        packageCode: code.trim(),
        packageNameEn: nameEn.trim(),
        packageNameAr: nameAr.trim() || null,
        checkCodes: codeList,
        prices,
      });
      setAuthorOpen(false);
      setCode('');
      setNameEn('');
      setNameAr('');
      setCheckCodes('');
      setPriceRows([EMPTY_PRICE]);
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFormError(queryErrorText(error, t));
    }
  };

  const columns: ColumnsType<ClientPackageDetail> = [
    { title: t('clients.packages.columnPackage'), dataIndex: 'packageCode', key: 'packageCode' },
    { title: t('clients.packages.nameEn'), dataIndex: 'packageNameEn', key: 'packageNameEn' },
    {
      title: t('clients.packages.columnVersion'),
      dataIndex: 'version',
      key: 'version',
      render: (value: number) => `v${value}`,
    },
    { title: t('clients.packages.columnOrigin'), dataIndex: 'origin', key: 'origin' },
    {
      title: t('clients.packages.columnStatus'),
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusTag kind="configuration" value={value} />,
    },
    {
      title: t('clients.packages.columnPrice'),
      key: 'price',
      render: (_value, record) => `${record.price} ${record.currency}`,
    },
    {
      title: t('clients.packages.columnChecks'),
      key: 'checks',
      render: (_value, record) => record.checkCodes.join(', ') || '—',
    },
    {
      title: t('clients.packages.columnPrices'),
      key: 'prices',
      render: (_value, record) =>
        record.prices.map((price) => `${price.currencyCode} ${price.amount}`).join(' · ') || '—',
    },
  ];

  if (canWrite) {
    columns.push({
      title: t('clients.packages.retire'),
      key: 'actions',
      render: (_value, record) => (
        <Popconfirm
          title={t('clients.packages.retireConfirm', { code: record.packageCode })}
          onConfirm={() => void run(() => retire.mutateAsync(record.id))}
        >
          <Button size="small" danger>
            {t('clients.packages.retire')}
          </Button>
        </Popconfirm>
      ),
    });
  }

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card
        size="small"
        title={t('clients.packages.title')}
        extra={
          canWrite ? (
            <Space size="small">
              <Button size="small" onClick={() => setAdoptOpen(true)}>
                {t('clients.packages.adopt')}
              </Button>
              <Button size="small" type="primary" onClick={() => setAuthorOpen(true)}>
                {t('clients.packages.author')}
              </Button>
            </Space>
          ) : undefined
        }
      >
        <Typography.Paragraph type="secondary">{t('clients.packages.subtitle')}</Typography.Paragraph>

        {success ? (
          <Alert type="success" showIcon message={success} style={{ marginBottom: 12 }} />
        ) : null}
        {failure ? <Alert type="error" showIcon message={failure} style={{ marginBottom: 12 }} /> : null}

        <DataTable<ClientPackageDetail>
          rowKey="id"
          loading={packages.isPending}
          error={packages.isError ? queryErrorText(packages.error, t) : undefined}
          onRetry={() => {
            void packages.refetch();
          }}
          columns={columns}
          dataSource={packages.data ?? []}
          emptyText={t('clients.packages.empty')}
        />
      </Card>

      <Modal
        open={adoptOpen}
        title={t('clients.packages.adoptTitle')}
        okButtonProps={{ disabled: !adoptId, loading: adopt.isPending }}
        onOk={() => void handleAdopt()}
        onCancel={() => setAdoptOpen(false)}
        destroyOnClose
      >
        <Field label={t('clients.packages.columnPackage')} htmlFor="adopt-package">
          <Select
            id="adopt-package"
            showSearch
            optionFilterProp="label"
            value={adoptId}
            onChange={setAdoptId}
            style={{ width: '100%' }}
            notFoundContent={t('clients.packages.adoptEmpty')}
            options={(catalogue.data?.items ?? []).map((item) => ({
              value: item.id,
              label: `${item.packageCode} v${item.currentVersion}`,
            }))}
          />
        </Field>
      </Modal>

      <Modal
        open={authorOpen}
        title={t('clients.packages.authorTitle')}
        okButtonProps={{ loading: author.isPending }}
        onOk={() => void handleAuthor()}
        onCancel={() => setAuthorOpen(false)}
        width={640}
        destroyOnClose
      >
        <Space direction="vertical" size="middle" style={{ width: '100%', marginTop: 12 }}>
          <Space wrap size="middle" align="start">
            <Field label={t('clients.packages.code')} htmlFor="pkg-code">
              <Input
                id="pkg-code"
                value={code}
                onChange={(event) => setCode(event.target.value)}
                style={{ width: 180 }}
              />
            </Field>
            <Field label={t('clients.packages.nameEn')} htmlFor="pkg-name-en">
              <Input
                id="pkg-name-en"
                value={nameEn}
                onChange={(event) => setNameEn(event.target.value)}
                style={{ width: 220 }}
              />
            </Field>
            <Field label={t('clients.packages.nameAr')} htmlFor="pkg-name-ar">
              <Input
                id="pkg-name-ar"
                value={nameAr}
                onChange={(event) => setNameAr(event.target.value)}
                style={{ width: 220 }}
              />
            </Field>
          </Space>

          <Field label={t('clients.packages.checkCodes')} htmlFor="pkg-checks">
            <Input
              id="pkg-checks"
              value={checkCodes}
              onChange={(event) => setCheckCodes(event.target.value)}
              style={{ width: 420 }}
            />
          </Field>

          <Space direction="vertical" size="small">
            {priceRows.map((row, index) => (
              <Space key={index} align="end" wrap>
                <Field label={t('clients.packages.priceCurrency')} htmlFor={`pkg-currency-${index}`}>
                  <Input
                    id={`pkg-currency-${index}`}
                    value={row.currencyCode}
                    onChange={(event) => updateRow(index, { currencyCode: event.target.value })}
                    style={{ width: 110 }}
                  />
                </Field>
                <Field label={t('clients.packages.priceAmount')} htmlFor={`pkg-amount-${index}`}>
                  <InputNumber
                    id={`pkg-amount-${index}`}
                    min={0}
                    value={row.amount}
                    onChange={(value) => updateRow(index, { amount: value ?? 0 })}
                  />
                </Field>
                <Space size="small">
                  <span>{t('clients.packages.inclusive')}</span>
                  <Switch
                    checked={row.inclusive}
                    onChange={(checked) => updateRow(index, { inclusive: checked })}
                  />
                </Space>
                {priceRows.length > 1 ? (
                  <Button
                    size="small"
                    danger
                    onClick={() =>
                      setPriceRows((rows) => rows.filter((_row, position) => position !== index))
                    }
                  >
                    {t('clients.packages.retire')}
                  </Button>
                ) : null}
              </Space>
            ))}
            <Button size="small" onClick={() => setPriceRows((rows) => [...rows, EMPTY_PRICE])}>
              {t('clients.packages.addPrice')}
            </Button>
          </Space>

          {formError ? <Alert type="error" showIcon message={formError} /> : null}
        </Space>
      </Modal>
    </Space>
  );
}
