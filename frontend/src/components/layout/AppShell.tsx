import { Avatar, Button, Dropdown, Layout, Space, type MenuProps } from 'antd';
import { LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Outlet, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { BrandWordmark } from '@/components/BrandWordmark';
import { LanguageSwitch } from '@/components/LanguageSwitch';

const { Header, Content } = Layout;

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const first = parts[0]?.charAt(0) ?? '?';
  const last = parts.length > 1 ? (parts[parts.length - 1]?.charAt(0) ?? '') : '';
  return `${first}${last}`.toUpperCase();
}

/**
 * Wave 0 shell: the topbar only (wordmark, language, user menu). The navigation rail, route menu
 * and breadcrumbs arrive with the shell wave — see docs/wiki/17-Frontend-Roadmap.md.
 */
export function AppShell() {
  const { session, signOut } = useAuth();
  const { t } = useTranslation();
  const navigate = useNavigate();
  const user = session?.user;

  if (!user) return null; // <RequireAuth> already redirects the anonymous case.

  const handleSignOut = async () => {
    await signOut();
    navigate('/login', { replace: true });
  };

  const items: MenuProps['items'] = [
    {
      key: 'sign-out',
      icon: <LogOut size={16} aria-hidden />,
      label: t('common.signOut'),
      onClick: () => {
        void handleSignOut();
      },
    },
  ];

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Header
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 'var(--of-space-lg)',
          borderBottom: '1px solid var(--of-color-border-soft)',
          position: 'sticky',
          top: 0,
          zIndex: 10,
        }}
      >
        <BrandWordmark size={22} />

        <Space size="middle" align="center">
          <LanguageSwitch />
          <Dropdown menu={{ items }} trigger={['click']} placement="bottomRight">
            <Button type="text" style={{ height: 44, paddingInline: 8 }}>
              <Space size="small">
                <Avatar size={30} style={{ backgroundColor: 'var(--of-color-primary)', fontSize: 12 }}>
                  {initials(user.employeeName)}
                </Avatar>
                <span
                  style={{
                    display: 'flex',
                    flexDirection: 'column',
                    alignItems: 'flex-start',
                    lineHeight: 1.25,
                  }}
                >
                  <span style={{ fontWeight: 600, fontSize: 13 }}>{user.employeeName}</span>
                  <span style={{ fontSize: 11, color: 'var(--of-color-ink-muted)' }}>
                    {user.employeeCode ?? user.userId}
                  </span>
                </span>
              </Space>
            </Button>
          </Dropdown>
        </Space>
      </Header>

      <Content style={{ padding: 'var(--of-space-xl)', width: '100%', maxWidth: 1120, marginInline: 'auto' }}>
        <Outlet />
      </Content>
    </Layout>
  );
}
