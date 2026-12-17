import { Button, Card, Descriptions, Space, Tag, Typography } from 'antd';
import dayjs from 'dayjs';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { landingPathFor } from '@/app/landing';

const MAX_VISIBLE_PERMISSIONS = 12;

/**
 * Home for a signed-in staff member. Shows exactly what the token says about the user and, when the
 * role map sends them to a dashboard Wave 2 has shipped, a shortcut to it. It stays the fallback
 * landing for roles without a dashboard.
 */
export function HomePage() {
  const { session, user, signOut } = useAuth();
  const { t } = useTranslation();
  const navigate = useNavigate();

  if (!session || !user) return null;

  const landing = landingPathFor(user);
  const visiblePermissions = user.permissions.slice(0, MAX_VISIBLE_PERMISSIONS);
  const hiddenPermissions = user.permissions.length - visiblePermissions.length;

  const handleSignOut = async () => {
    await signOut();
    navigate('/login', { replace: true });
  };

  const items = [
    { key: 'code', label: t('home.employeeCode'), children: user.employeeCode ?? '—' },
    { key: 'type', label: t('home.userType'), children: user.userType },
    {
      key: 'roles',
      label: t('home.roles'),
      children: user.roleCodes.length ? (
        <Space size={[4, 4]} wrap>
          {user.roleCodes.map((role) => (
            <Tag key={role}>{role}</Tag>
          ))}
        </Space>
      ) : (
        t('home.noRoles')
      ),
    },
    {
      key: 'expires',
      label: t('home.sessionExpires'),
      children: dayjs(session.expiresAt).format('YYYY-MM-DD HH:mm'),
    },
  ];

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card>
        <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
          {t('home.title', { name: user.employeeName })}
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
          {t('home.subtitle')}
        </Typography.Paragraph>
      </Card>

      <Card
        title={t('home.signedInAs')}
        extra={
          <Button
            onClick={() => {
              void handleSignOut();
            }}
          >
            {t('common.signOut')}
          </Button>
        }
      >
        <Descriptions column={{ xs: 1, sm: 2 }} size="small" colon={false} items={items} />

        <div style={{ marginTop: 'var(--of-space-lg)' }}>
          <div className="of-field__label" style={{ marginBottom: 'var(--of-space-xs)' }}>
            {t('home.permissions')} · {t('home.permissionCount', { count: user.permissions.length })}
          </div>
          <Space size={[4, 4]} wrap>
            {visiblePermissions.map((permission) => (
              <Tag key={permission} style={{ marginInlineEnd: 0 }}>
                {permission}
              </Tag>
            ))}
            {hiddenPermissions > 0 ? <Tag style={{ marginInlineEnd: 0 }}>+{hiddenPermissions}</Tag> : null}
          </Space>
        </div>
      </Card>

      {landing !== '/home' ? (
        <Card title={t('home.dashboardReady')} extra={<Tag color="blue">{landing}</Tag>}>
          <Typography.Paragraph type="secondary" style={{ marginBottom: 'var(--of-space-md)' }}>
            {t('home.dashboardReadyBody')}
          </Typography.Paragraph>
          <Button type="primary" onClick={() => navigate(landing)}>
            {t('home.openDashboard')}
          </Button>
        </Card>
      ) : null}
    </Space>
  );
}
