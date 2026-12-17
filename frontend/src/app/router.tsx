import { createBrowserRouter, Navigate } from 'react-router-dom';
import { RequireAuth, RequireGuest, RequirePermission } from '@/app/guards';
import { AppShell } from '@/components/layout/AppShell';
import { LoginPage } from '@/modules/auth/pages/LoginPage';
import { VerifyOtpPage } from '@/modules/auth/pages/VerifyOtpPage';
import { AdminDashboardPage } from '@/modules/dashboard/pages/AdminDashboardPage';
import { HomePage } from '@/modules/home/pages/HomePage';
import { KamDashboardPage } from '@/modules/kam/pages/KamDashboardPage';
import { OperationsDashboardPage } from '@/modules/operations/pages/OperationsDashboardPage';

/**
 * Wave 0 routes plus the Wave 2 dashboards. Each dashboard sits behind the permission its landing
 * rule already uses (`clients.reports.read` for the admin board), so a deep link without the code
 * shows the shared notice instead of a wall of 403 tiles. The shell wave turns this list into the
 * permission-aware route table from `src/routes/menu.ts`.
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
      { path: 'home', element: <HomePage /> },
      {
        path: 'dashboard',
        element: (
          <RequirePermission permission="clients.reports.read">
            <AdminDashboardPage />
          </RequirePermission>
        ),
      },
      {
        path: 'kam',
        element: (
          <RequirePermission permission="clients.read">
            <KamDashboardPage />
          </RequirePermission>
        ),
      },
      // Any signed-in staff member may open /operations; each tile gates on its own permission.
      { path: 'operations', element: <OperationsDashboardPage /> },
    ],
  },
  { path: '*', element: <Navigate to="/" replace /> },
]);
