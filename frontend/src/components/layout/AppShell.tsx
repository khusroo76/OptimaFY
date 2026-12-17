import type { MenuProps } from 'antd';
import { Avatar, Breadcrumb, Button, Dropdown, Input, Layout, Menu, Popover, Skeleton, Space, Tooltip, Typography } from 'antd';
import { Bell, LogOut, Menu as MenuIcon, Search } from 'lucide-react';
import { Suspense, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { BrandWordmark } from '@/components/BrandWordmark';
import { ErrorBoundary } from '@/components/ErrorBoundary';
import { LanguageSwitch } from '@/components/LanguageSwitch';
import { MockBadge } from '@/components/MockBadge';
import { SessionWatch } from '@/components/layout/SessionWatch';
import { breadcrumbTrail, menuItemFor, visibleMenu, type MenuItem } from '@/routes/menu';

const { Header, Content, Sider } = Layout;

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const first = parts[0]?.charAt(0) ?? '?';
  const last = parts.length > 1 ? (parts[parts.length - 1]?.charAt(0) ?? '') : '';
  return `${first}${last}`.toUpperCase();
}

/**
 * The shell (Wave 1): sidebar, topbar and content outlet. Every navigation entry comes from the
 * one menu tree in `src/routes/menu.ts` — the sidebar renders the sections this user may read, the
 * breadcrumbs resolve the current pathname through the same tree, and a user never sees an entry
 * they cannot open. The route guards read `menuPermissionFor` in `router.tsx`.
 */
export function AppShell() {
  const { session, signOut } = useAuth();
  const { t } = useTranslation();
  const navigate = useNavigate();
  const location = useLocation();
  const [collapsed, setCollapsed] = useState(false);
  const user = session?.user;

  const sections = useMemo(() => visibleMenu(user ?? null), [user]);

  if (!user) return null; // <RequireAuth> already redirects the anonymous case.

  const toMenuItem = (item: MenuItem): NonNullable<MenuProps['items']>[number] => {
    const Icon = item.icon;
    return {
      key: item.path,
      icon: <Icon size={16} aria-hidden />,
      label: t(item.labelKey),
    };
  };

  const menuItems: MenuProps['items'] = collapsed
    ? sections.flatMap((section) => section.items.map(toMenuItem))
    : sections.map((section) => ({
        type: 'group' as const,
        key: section.key,
        label: t(section.labelKey),
        children: section.items.map(toMenuItem),
      }));

  const match = menuItemFor(location.pathname);
  const selectedKeys = match ? [match.item.path] : [];
  const crumbs = breadcrumbTrail(location.pathname);

  const handleSignOut = async () => {
    await signOut();
    navigate('/login', { replace: true });
  };

  const userMenuItems: MenuProps['items'] = [
    {
      key: 'sign-out',
      icon: <LogOut size={16} aria-hidden />,
      label: t('common.signOut'),
      onClick: () => {
        void handleSignOut();
      },
    },
  ];

  const notifications = (
    <Space direction="vertical" size="small" style={{ maxWidth: 280 }}>
      <MockBadge gap="B7" />
      <Typography.Text type="secondary">{t('shell.notificationsGap')}</Typography.Text>
    </Space>
  );

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <a className="of-skip-link" href="#of-main">
        {t('shell.skipToContent')}
      </a>

      <Sider
        collapsible
        collapsed={collapsed}
        trigger={null}
        width={232}
        collapsedWidth={64}
        breakpoint="lg"
        onBreakpoint={(broken) => setCollapsed(broken)}
        className="of-sider"
      >
        <div className="of-sider__brand">{collapsed ? null : <BrandWordmark size={20} />}</div>
        <nav aria-label={t('nav.navigation')}>
          <Menu
            mode="inline"
            items={menuItems}
            selectedKeys={selectedKeys}
            onClick={({ key }) => navigate(key)}
            style={{ borderInlineEnd: 'none' }}
          />
        </nav>
      </Sider>

      <Layout>
        <Header className="of-shell__header">
          <Space align="center" size="small" style={{ minWidth: 0 }}>
            <Button
              type="text"
              icon={<MenuIcon size={18} aria-hidden />}
              aria-label={t(collapsed ? 'nav.expand' : 'nav.collapse')}
              aria-expanded={!collapsed}
              onClick={() => setCollapsed((value) => !value)}
            />
            <Breadcrumb
              items={crumbs.map((crumb) => ({
                title: crumb.path ? <Link to={crumb.path}>{t(crumb.labelKey)}</Link> : t(crumb.labelKey),
              }))}
            />
          </Space>

          <Space size="small" align="center">
            <Tooltip title={t('shell.searchGap')}>
              <span>
                <Input
                  disabled
                  prefix={<Search size={16} aria-hidden />}
                  placeholder={t('shell.searchPlaceholder')}
                  aria-label={t('shell.searchLabel')}
                  style={{ width: 240 }}
                />
              </span>
            </Tooltip>

            <Popover
              trigger="click"
              placement="bottomRight"
              title={t('shell.notifications')}
              content={notifications}
            >
              <Button type="text" icon={<Bell size={18} aria-hidden />} aria-label={t('shell.notifications')} />
            </Popover>

            <LanguageSwitch />
            <Dropdown menu={{ items: userMenuItems }} trigger={['click']} placement="bottomRight">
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

        {/* AntD's `Content` already renders the page's single `<main>` landmark: the skip link and
            the focus ring target it directly rather than nesting a second `<main>`. */}
        <Content id="of-main" tabIndex={-1} className="of-shell__content">
          <ErrorBoundary key={location.pathname}>
            <Suspense fallback={<Skeleton active paragraph={{ rows: 6 }} />}>
              <Outlet />
            </Suspense>
          </ErrorBoundary>
        </Content>
      </Layout>

      <SessionWatch />
    </Layout>
  );
}
