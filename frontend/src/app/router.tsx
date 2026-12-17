import { lazy, type ComponentType, type LazyExoticComponent, type ReactNode } from 'react';
import { createBrowserRouter, Navigate } from 'react-router-dom';
import { RequireAuth, RequireGuest, RequirePermission } from '@/app/guards';
import { AppShell } from '@/components/layout/AppShell';
import { LoginPage } from '@/modules/auth/pages/LoginPage';
import { VerifyOtpPage } from '@/modules/auth/pages/VerifyOtpPage';
import { MENU, menuPermissionFor } from '@/routes/menu';

/**
 * One lazy chunk per screen (FR-X-05). The keys are the menu paths; a menu entry with no page
 * here registers no route, so the sidebar can never link to a screen this build does not carry.
 */
const PAGES: Record<string, LazyExoticComponent<ComponentType>> = {
  '/home': lazy(() => import('@/modules/home/pages/HomePage').then((module) => ({ default: module.HomePage }))),
  '/clients': lazy(() =>
    import('@/modules/clients/pages/ClientsListPage').then((module) => ({ default: module.ClientsListPage })),
  ),
  '/dashboard': lazy(() =>
    import('@/modules/dashboard/pages/AdminDashboardPage').then((module) => ({
      default: module.AdminDashboardPage,
    })),
  ),
  '/kam': lazy(() =>
    import('@/modules/kam/pages/KamDashboardPage').then((module) => ({ default: module.KamDashboardPage })),
  ),
  '/operations': lazy(() =>
    import('@/modules/operations/pages/OperationsDashboardPage').then((module) => ({
      default: module.OperationsDashboardPage,
    })),
  ),
};

/**
 * Child screens that are not sidebar entries: the wizard and the 8-tab workspace. Each still derives
 * its guard from the one menu tree (`menuPermissionFor` matches the longest prefix, so both inherit
 * `/clients`), except the wizard, which demands the write code the list does not carry.
 */
const SUB_ROUTES: readonly {
  path: string;
  page: LazyExoticComponent<ComponentType>;
  permission?: string;
}[] = [
  {
    path: 'clients/new',
    page: lazy(() =>
      import('@/modules/clients/pages/NewClientWizardPage').then((module) => ({
        default: module.NewClientWizardPage,
      })),
    ),
    permission: 'clients.write',
  },
  {
    path: 'clients/:clientId',
    page: lazy(() =>
      import('@/modules/clients/pages/ClientWorkspacePage').then((module) => ({
        default: module.ClientWorkspacePage,
      })),
    ),
  },
];

/** Guard from the one menu tree: an entry that declares a permission gets `<RequirePermission>`. */
function guarded(path: string, element: ReactNode, permission = menuPermissionFor(path)): ReactNode {
  return permission ? <RequirePermission permission={permission}>{element}</RequirePermission> : element;
}

/**
 * Routes are derived from `src/routes/menu.ts`: every menu entry with a page is registered under
 * the shell, behind the permission its entry declares (FR-10). Auth screens sit outside the shell.
 */
export const router = createBrowserRouter([
  {
    path: '/login',
    element: (
      <RequireGuest>
        <LoginPage />
      </RequireGuest>
    ),
  },
  {
    path: '/login/verify',
    element: (
      <RequireGuest>
        <VerifyOtpPage />
      </RequireGuest>
    ),
  },
  {
    path: '/',
    element: (
      <RequireAuth>
        <AppShell />
      </RequireAuth>
    ),
    children: [
      { index: true, element: <Navigate to="/home" replace /> },
      ...MENU.flatMap((section) =>
        section.items.flatMap((item) => {
          const Page = PAGES[item.path];
          if (!Page) return [];
          return [{ path: item.path.replace(/^\//, ''), element: guarded(item.path, <Page />) }];
        }),
      ),
      ...SUB_ROUTES.map(({ path, page: Page, permission }) => ({
        path,
        element: guarded(`/${path}`, <Page />, permission),
      })),
    ],
  },
  { path: '*', element: <Navigate to="/" replace /> },
]);
