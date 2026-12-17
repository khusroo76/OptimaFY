import { zodResolver } from '@hookform/resolvers/zod';
import { Button, Input, Space } from 'antd';
import { useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { BrandWordmark } from '@/components/BrandWordmark';
import { ErrorState } from '@/components/ErrorState';
import { Field } from '@/components/Field';
import { LanguageSwitch } from '@/components/LanguageSwitch';
import { mapAuthFieldErrors, translateAuthError } from '@/modules/auth/errors';
import { otpSchema, type OtpFormValues } from '@/modules/auth/schema';
import { toApiError } from '@/services/http';

/**
 * The second step (FR-06) opens only when the host answered the password step with a challenge.
 * The code is never shown, echoed, or put in a URL; six digits only and the value is never logged.
 */
export function VerifyOtpPage() {
  const { t } = useTranslation();
  const { pending, verifyOtp, cancelChallenge } = useAuth();
  const navigate = useNavigate();
  const [formError, setFormError] = useState<string | null>(null);

  const {
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<OtpFormValues>({
    resolver: zodResolver(otpSchema(t)),
    defaultValues: { code: '' },
  });

  if (!pending) return <Navigate to="/login" replace />;

  const identifier = pending.identifier;

  const onSubmit = handleSubmit(async (values) => {
    setFormError(null);

    try {
      await verifyOtp(values.code);
      // On success the session is live and <RequireGuest> forwards to the landing route.
    } catch (error) {
      const apiError = toApiError(error);
      const mapped = mapAuthFieldErrors(t, 'otp', apiError, ['otp', 'code']);
      const first = mapped[0];

      if (first) setError('code', { type: 'server', message: first.message });
      else setFormError(translateAuthError(t, 'otp', apiError));
    }
  });

  const handleDifferentAccount = () => {
    cancelChallenge();
    navigate('/login', { replace: true });
  };

  return (
    <main className="of-auth">
      <div className="of-auth__top">
        <BrandWordmark size={26} />
        <LanguageSwitch />
      </div>

      <section className="of-auth__card" aria-labelledby="otp-title">
        <h1 id="otp-title" className="of-auth__title">
          {t('auth.otp.title')}
        </h1>
        <p className="of-auth__subtitle">{t('auth.otp.subtitle', { identifier })}</p>

        {formError ? <ErrorState message={formError} /> : null}

        <form onSubmit={(event) => void onSubmit(event)} noValidate>
          <Field label={t('auth.otp.code')} htmlFor="otp-code" error={errors.code?.message}>
            <Controller
              control={control}
              name="code"
              render={({ field }) => (
                <Input
                  id="otp-code"
                  value={field.value}
                  onBlur={field.onBlur}
                  onChange={(event) => field.onChange(event.target.value.replace(/\D/g, '').slice(0, 6))}
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  maxLength={6}
                  placeholder="000000"
                  aria-invalid={!!errors.code}
                  style={{ letterSpacing: '0.35em', fontSize: 18 }}
                />
              )}
            />
          </Field>

          <Space direction="vertical" size="small" style={{ width: '100%' }}>
            <Button type="primary" htmlType="submit" block loading={isSubmitting}>
              {isSubmitting ? t('auth.otp.submitting') : t('auth.otp.submit')}
            </Button>
            <Button type="text" block onClick={handleDifferentAccount}>
              {t('auth.otp.differentAccount')}
            </Button>
          </Space>
        </form>
      </section>

      <p className="of-auth__footer">{t('auth.securityNote')}</p>
    </main>
  );
}
