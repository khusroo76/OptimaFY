import { Spin } from 'antd';
import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from '@/app/AuthProvider';
import { landingPathFor } from '@/app/landing';

function FullPageLoader() {
  const { t } = useTranslation();
  return (
    <div
      style={{ minHeight: '100vh', display: 'grid', placeItems: 'center', background: 'var(--of-color-layout)' }}
      aria-busy="true"
      aria-label={t('common.loading')}
    >
      <Spin size="large" />
    </div>
  );
}

/** Signed-in only; an anonymous visitor is sent to /login remembering where they were going (FR-08). */
export function RequireAuth({ children }: { children: ReactNode }) {
  const { status, session } = useAuth();
  const location = useLocation();

  if (status === 'loading') return <FullPageLoader />;
  if (!session) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />;
  }

  return <>{children}</>;
}

/** Anonymous only: a signed-in user is sent on to their landing route. */
export function RequireGuest({ children }: { children: ReactNode }) {
  const { status, session, pending } = useAuth();
  const location = useLocation();

  if (status === 'loading') return <FullPageLoader />;

  if (session && !pending) {
    const from = (location.state as { from?: string } | null)?.from;
    return <Navigate to={from ?? landingPathFor(session.user)} replace />;
  }

  return <>{children}</>;
}
