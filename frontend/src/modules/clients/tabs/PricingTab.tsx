import { Alert, Button, Card, Checkbox, Input, InputNumber, Popconfirm, Select, Space, Switch, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import dayjs from 'dayjs';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { DataTable } from '@/components/DataTable';
import { ErrorState } from '@/components/ErrorState';
import { Field } from '@/components/Field';
import { queryErrorText } from '@/components/queryHelpers';
import {
  useClientPackages,
  useQuotePackage,
  useRemovePrice,
  useSetPrice,
} from '@/modules/clients/hooks';
import type { ClientPackagePrice, PackageQuoteLine } from '@/types/api';

/**
 * FR-CL-08 — pricing: one amount per currency per package (nothing converts), plus the quote that
 * adds the selected optional members to the package price.
 */
export function PricingTab({ clientId }: { clientId: string }) {
  const { t } = useTranslation();
  const canWrite = useCan('prices.write');
  const packages = useClientPackages(clientId);
  const setPrice = useSetPrice(clientId);
  const removePrice = useRemovePrice(clientId);
  const quote = useQuotePackage(clientId);

  const items = packages.data ?? [];
  const [selectedId, setSelectedId] = useState<string | undefined>(undefined);
  const selected = items.find((item) => item.id === selectedId) ?? items[0] ?? null;

  const [currency, setCurrency] = useState('');
  const [amount, setAmount] = useState(0);
  const [inclusive, setInclusive] = useState(false);
  const [optional, setOptional] = useState<string[]>([]);
  const [failure, setFailure] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const handleSetPrice = async () => {
    setFailure(null);
    setSuccess(null);
    if (!selected || currency.trim().length === 0) return;

    try {
      await setPrice.mutateAsync({
        packageId: selected.id,
        currencyCode: currency.trim().toUpperCase(),
        body: { amount, isPriceInclusiveWithTax: inclusive },
      });
      setCurrency('');
      setAmount(0);
      setInclusive(false);
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleRemove = async (currencyCode: string) => {
    if (!selected) return;
    setFailure(null);
    setSuccess(null);
    try {
      await removePrice.mutateAsync({ packageId: selected.id, currencyCode });
      setSuccess(t('clients.onboarding.done'));
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleQuote = async () => {
    setFailure(null);
    try {
      await quote.mutateAsync(optional);
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const priceColumns: ColumnsType<ClientPackagePrice> = [
    { title: t('clients.pricing.columnCurrency'), dataIndex: 'currencyCode', key: 'currencyCode' },
    { title: t('clients.pricing.columnAmount'), dataIndex: 'amount', key: 'amount', align: 'right' },
    {
      title: t('clients.pricing.columnInclusive'),
      dataIndex: 'isPriceInclusiveWithTax',
      key: 'isPriceInclusiveWithTax',
      render: (value: boolean) => (value ? '✓' : '—'),
    },
    {
      title: t('clients.pricing.columnUpdated'),
      dataIndex: 'updatedAt',
      key: 'updatedAt',
      render: (value: string) => dayjs(value).format('YYYY-MM-DD HH:mm'),
    },
  ];

  if (canWrite) {
    priceColumns.push({
      title: t('clients.pricing.remove'),
      key: 'remove',
      render: (_value, record) => (
        <Popconfirm
          title={t('clients.pricing.removeConfirm', {
            currency: record.currencyCode,
            package: selected?.packageCode ?? '',
          })}
          onConfirm={() => void handleRemove(record.currencyCode)}
        >
          <Button size="small" danger>
            {t('clients.pricing.remove')}
          </Button>
        </Popconfirm>
      ),
    });
  }

  const quoteColumns: ColumnsType<PackageQuoteLine> = [
    { title: t('clients.checks.columnCheck'), dataIndex: 'checkCode', key: 'checkCode' },
    { title: t('clients.checks.columnFamily'), dataIndex: 'family', key: 'family' },
    {
      title: t('clients.pricing.optionalChecks'),
      dataIndex: 'isOptional',
      key: 'isOptional',
      render: (value: boolean) => (value ? '✓' : '—'),
    },
    {
      title: t('clients.pricing.columnAmount'),
      dataIndex: 'unitCost',
      key: 'unitCost',
      render: (value?: number | null) => (value === null || value === undefined ? '—' : value),
    },
  ];

  const quoteData = quote.data;
  const quoteOptional = (quoteData?.lines ?? []).filter((line) => line.isOptional);

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card size="small" title={t('clients.pricing.title')}>
        <Typography.Paragraph type="secondary">{t('clients.pricing.subtitle')}</Typography.Paragraph>

        {success ? (
          <Alert type="success" showIcon message={success} style={{ marginBottom: 12 }} />
        ) : null}
        {failure ? <Alert type="error" showIcon message={failure} style={{ marginBottom: 12 }} /> : null}

        <Field label={t('clients.pricing.selectPackage')} htmlFor="pricing-package">
          <Select
            id="pricing-package"
            value={selected?.id}
            onChange={setSelectedId}
            placeholder={t('clients.pricing.selectPackage')}
            style={{ width: 320 }}
            options={items.map((item) => ({
              value: item.id,
              label: `${item.packageCode} v${item.version}`,
            }))}
          />
        </Field>

        {selected ? (
          <>
            <Typography.Title level={5} style={{ marginTop: 16 }}>
              {t('clients.pricing.priceList')} — {selected.packageNameEn}
            </Typography.Title>
            <DataTable<ClientPackagePrice>
              rowKey="currencyCode"
              columns={priceColumns}
              dataSource={selected.prices}
              emptyText={t('clients.pricing.noPrices')}
            />

            {canWrite ? (
              <Space wrap size="middle" align="end" style={{ marginTop: 16 }}>
                <Field label={t('clients.pricing.columnCurrency')} htmlFor="price-currency">
                  <Input
                    id="price-currency"
                    value={currency}
                    onChange={(event) => setCurrency(event.target.value)}
                    style={{ width: 110 }}
                  />
                </Field>
                <Field label={t('clients.pricing.columnAmount')} htmlFor="price-amount">
                  <InputNumber
                    id="price-amount"
                    min={0}
                    value={amount}
                    onChange={(value) => setAmount(value ?? 0)}
                  />
                </Field>
                <Space size="small">
                  <span>{t('clients.pricing.columnInclusive')}</span>
                  <Switch checked={inclusive} onChange={setInclusive} />
                </Space>
                <Button
                  type="primary"
                  loading={setPrice.isPending}
                  onClick={() => void handleSetPrice()}
                >
                  {t('clients.pricing.setPrice')}
                </Button>
              </Space>
            ) : null}
          </>
        ) : (
          <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>
            {t('clients.pricing.quoteEmpty')}
          </Typography.Paragraph>
        )}
      </Card>

      <Card
        size="small"
        title={t('clients.pricing.quoteTitle')}
        extra={
          <Button size="small" loading={quote.isPending} onClick={() => void handleQuote()}>
            {t('clients.pricing.quote')}
          </Button>
        }
      >
        <Typography.Paragraph type="secondary">{t('clients.pricing.quoteHint')}</Typography.Paragraph>

        {quote.isError ? <ErrorState message={queryErrorText(quote.error, t)} /> : null}

        {quoteData ? (
          <Space direction="vertical" size="middle" style={{ width: '100%' }}>
            <Space wrap size="large">
              <div>
                <strong>{t('clients.pricing.packagePrice')}: </strong>
                {quoteData.packagePrice} {quoteData.currency} ({quoteData.packageCode} v
                {quoteData.version})
              </div>
              <div>
                <strong>{t('clients.pricing.total')}: </strong>
                {quoteData.total} {quoteData.currency}
              </div>
            </Space>

            {quoteOptional.length > 0 ? (
              <Checkbox.Group
                value={optional}
                onChange={(values) => setOptional(values as string[])}
                options={quoteOptional.map((line) => line.checkCode)}
              />
            ) : null}

            <DataTable<PackageQuoteLine>
              rowKey="checkCode"
              columns={quoteColumns}
              dataSource={quoteData.lines}
              emptyText={t('clients.checks.empty')}
            />
          </Space>
        ) : quote.isPending ? null : (
          <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
            {t('clients.pricing.quoteEmpty')}
          </Typography.Paragraph>
        )}
      </Card>
    </Space>
  );
}
