import { zodResolver } from '@hookform/resolvers/zod';
import { Alert, Button, Checkbox, Input, Select } from 'antd';
import { useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { BrandWordmark } from '@/components/BrandWordmark';
import { ErrorState } from '@/components/ErrorState';
import { Field } from '@/components/Field';
import { LanguageSwitch } from '@/components/LanguageSwitch';
import { env } from '@/config/env';
import { mapAuthFieldErrors, translateAuthError } from '@/modules/auth/errors';
import { loginSchema, type LoginFormValues } from '@/modules/auth/schema';
import { toApiError } from '@/services/http';

/** Wave 0, FR-01/FR-04/FR-05/FR-07: internal staff sign-in. */
export function LoginPage() {
  const { t } = useTranslation();
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [formError, setFormError] = useState<string | null>(null);

  const from = (location.state as { from?: string } | null)?.from;

  const {
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema(t)),
    defaultValues: { userType: 'Internal', identifier: '', password: '', remember: false },
  });

  const onSubmit = handleSubmit(async (values) => {
    setFormError(null);

    try {
      const { needsOtp } = await signIn(
        { userType: values.userType, identifier: values.identifier, password: values.password },
        values.remember,
      );

      // A challenge only appears when the host echoes one; otherwise the session is live and
      // <RequireGuest> forwards to the landing route (or `from`).
      if (needsOtp) navigate('/login/verify');
    } catch (error) {
      const apiError = toApiError(error);
      const mapped = mapAuthFieldErrors(t, 'signin', apiError, ['identifier', 'password', 'userType']);

      for (const item of mapped) {
        setError(item.field as keyof LoginFormValues, { type: 'server', message: item.message });
      }
      if (mapped.length === 0) setFormError(translateAuthError(t, 'signin', apiError));
    }
  });

  return (
    <main className="of-auth">
      <div className="of-auth__top">
        <BrandWordmark size={26} />
        <LanguageSwitch />
      </div>

      <section className="of-auth__card" aria-labelledby="login-title">
        <h1 id="login-title" className="of-auth__title">
          {t('auth.title')}
        </h1>
        <p className="of-auth__subtitle">{t('auth.subtitle')}</p>

        {from ? <Alert type="info" showIcon message={t('auth.sessionExpired')} style={{ marginBottom: 16 }} /> : null}
        {env.devOtpStep ? (
          <Alert type="info" showIcon message={t('auth.devOtpNotice')} style={{ marginBottom: 16 }} />
        ) : null}
        {formError ? <ErrorState message={formError} /> : null}

        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <Field label={t('auth.userType')} htmlFor="userType" hint={t('auth.userTypeHint')}>
            <Controller
              control={control}
              name="userType"
              render={({ field }) => (
                <Select
                  id="userType"
                  value={field.value}
                  onChange={field.onChange}
                  onBlur={field.onBlur}
                  options={[
                    { value: 'Internal', label: t('auth.userTypeInternal') },
                    { value: 'Pro', label: t('auth.userTypePro'), disabled: true },
                    { value: 'Applicant', label: t('auth.userTypeApplicant'), disabled: true },
                  ]}
                />
              )}
            />
          </Field>

          {/* Ant Design inputs expose an imperative handle, not the DOM node, so every field goes
              through <Controller> instead of RHF's ref-based register(). */}
          <Controller
            control={control}
            name="identifier"
            render={({ field }) => (
              <Field label={t('auth.identifier')} htmlFor="identifier" error={errors.identifier?.message}>
                <Input
                  {...field}
                  id="identifier"
                  autoComplete="username"
                  placeholder={t('auth.identifierPlaceholder')}
                  aria-invalid={!!errors.identifier}
                />
              </Field>
            )}
          />

          <Controller
            control={control}
            name="password"
            render={({ field }) => (
              <Field label={t('auth.password')} htmlFor="password" error={errors.password?.message}>
                <Input.Password
                  {...field}
                  id="password"
                  autoComplete="current-password"
                  placeholder={t('auth.passwordPlaceholder')}
                  aria-invalid={!!errors.password}
                />
              </Field>
            )}
          />

          <div className="of-inline-row">
            <Controller
              control={control}
              name="remember"
              render={({ field }) => (
                <Checkbox checked={field.value} onChange={(event) => field.onChange(event.target.checked)}>
                  {t('auth.rememberMe')}
                </Checkbox>
              )}
            />
          </div>

          <Button type="primary" htmlType="submit" block loading={isSubmitting}>
            {isSubmitting ? t('auth.submitting') : t('auth.submit')}
          </Button>
        </form>
      </section>

      <p className="of-auth__footer">{t('auth.securityNote')}</p>
    </main>
  );
}
