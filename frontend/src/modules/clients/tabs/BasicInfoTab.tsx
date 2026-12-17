import { Alert, Button, Card, Input, Select, Space, Typography } from 'antd';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { Field } from '@/components/Field';
import { queryErrorText } from '@/components/queryHelpers';
import { useCountries, useSetClientCountry, useUpdateClient } from '@/modules/clients/hooks';
import type { ClientRecord } from '@/types/api';

/**
 * FR-CL-03 / FR-CL-05 — basic information. Every edit is a versioned write on the client timeline, so
 * the tab only exposes the master name/address pair plus the country, which freezes its label from
 * the master at the moment the code is submitted.
 */
export function BasicInfoTab({ clientId, client }: { clientId: string; client: ClientRecord }) {
  const { t } = useTranslation();
  const canWrite = useCan('clients.write');
  const canReadLookups = useCan('lookups.read');
  const update = useUpdateClient(clientId);
  const setCountry = useSetClientCountry(clientId);
  const countries = useCountries();

  const [nameEn, setNameEn] = useState(client.clientNameEn);
  const [nameAr, setNameAr] = useState(client.clientNameAr ?? '');
  const [addressEn, setAddressEn] = useState(client.clientAddressEn ?? '');
  const [addressAr, setAddressAr] = useState(client.clientAddressAr ?? '');
  const [country, setCountryCode] = useState<string | undefined>(client.countryCode ?? undefined);

  const [saved, setSaved] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const [countrySaved, setCountrySaved] = useState(false);
  const [countryFailure, setCountryFailure] = useState<string | null>(null);

  // A saved write refreshes the client row; mirror it back into the form fields.
  useEffect(() => {
    setNameEn(client.clientNameEn);
    setNameAr(client.clientNameAr ?? '');
    setAddressEn(client.clientAddressEn ?? '');
    setAddressAr(client.clientAddressAr ?? '');
    setCountryCode(client.countryCode ?? undefined);
  }, [client]);

  const handleSave = async () => {
    setSaved(false);
    setFailure(null);

    if (nameEn.trim().length === 0) {
      setFailure(t('clients.wizard.required', { field: t('clients.basic.nameEn') }));
      return;
    }
    if (addressEn.trim().length === 0) {
      setFailure(t('clients.wizard.required', { field: t('clients.basic.addressEn') }));
      return;
    }

    try {
      await update.mutateAsync({
        clientNameEn: nameEn.trim(),
        clientNameAr: nameAr.trim() || null,
        clientAddressEn: addressEn.trim(),
        clientAddressAr: addressAr.trim() || null,
      });
      setSaved(true);
    } catch (error) {
      setFailure(queryErrorText(error, t));
    }
  };

  const handleCountry = async () => {
    setCountrySaved(false);
    setCountryFailure(null);

    try {
      await setCountry.mutateAsync(country ?? null);
      setCountrySaved(true);
    } catch (error) {
      setCountryFailure(queryErrorText(error, t));
    }
  };

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card size="small" title={t('clients.basic.title')}>
        <Typography.Paragraph type="secondary">{t('clients.basic.subtitle')}</Typography.Paragraph>

        <Space wrap size="middle" align="start">
          <Field label={t('clients.basic.code')} htmlFor="client-code">
            <Input id="client-code" value={client.clientCode} disabled style={{ width: 200 }} />
          </Field>
          <Field label={t('clients.basic.nameEn')} htmlFor="client-name-en">
            <Input
              id="client-name-en"
              value={nameEn}
              disabled={!canWrite}
              onChange={(event) => setNameEn(event.target.value)}
              style={{ width: 260 }}
            />
          </Field>
          <Field label={t('clients.basic.nameAr')} htmlFor="client-name-ar">
            <Input
              id="client-name-ar"
              value={nameAr}
              disabled={!canWrite}
              onChange={(event) => setNameAr(event.target.value)}
              style={{ width: 260 }}
            />
          </Field>
        </Space>

        <Space wrap size="middle" align="start" style={{ marginTop: 12 }}>
          <Field label={t('clients.basic.addressEn')} htmlFor="client-address-en">
            <Input
              id="client-address-en"
              value={addressEn}
              disabled={!canWrite}
              onChange={(event) => setAddressEn(event.target.value)}
              style={{ width: 340 }}
            />
          </Field>
          <Field label={t('clients.basic.addressAr')} htmlFor="client-address-ar">
            <Input
              id="client-address-ar"
              value={addressAr}
              disabled={!canWrite}
              onChange={(event) => setAddressAr(event.target.value)}
              style={{ width: 340 }}
            />
          </Field>
        </Space>

        <div style={{ marginTop: 12 }}>
          <Button
            type="primary"
            disabled={!canWrite}
            loading={update.isPending}
            onClick={() => void handleSave()}
          >
            {t('clients.basic.save')}
          </Button>
        </div>

        {saved ? (
          <Alert type="success" showIcon message={t('clients.basic.saved')} style={{ marginTop: 12 }} />
        ) : null}
        {failure ? <Alert type="error" showIcon message={failure} style={{ marginTop: 12 }} /> : null}
      </Card>

      <Card size="small" title={t('clients.basic.country')} style={{ maxWidth: 520 }}>
        <Field
          label={t('clients.basic.country')}
          htmlFor="client-country"
          hint={t('clients.basic.countryHint')}
        >
          {canReadLookups ? (
            <Select
              id="client-country"
              allowClear
              showSearch
              optionFilterProp="label"
              value={country}
              disabled={!canWrite}
              onChange={(value) => setCountryCode(value)}
              placeholder={t('clients.basic.countryNone')}
              style={{ width: 320 }}
              options={(countries.data ?? []).map((item) => ({
                value: item.code,
                label: `${item.code} — ${item.nameEn}`,
              }))}
            />
          ) : (
            <Typography.Text>{client.countryCode || t('clients.basic.countryNone')}</Typography.Text>
          )}
        </Field>

        {canWrite ? (
          <Button loading={setCountry.isPending} onClick={() => void handleCountry()}>
            {t('clients.basic.saveCountry')}
          </Button>
        ) : null}

        {countrySaved ? (
          <Alert type="success" showIcon message={t('clients.basic.saved')} style={{ marginTop: 12 }} />
        ) : null}
        {countryFailure ? (
          <Alert type="error" showIcon message={countryFailure} style={{ marginTop: 12 }} />
        ) : null}
      </Card>
    </Space>
  );
}
