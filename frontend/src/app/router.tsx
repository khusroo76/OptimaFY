import { createBrowserRouter, Navigate } from 'react-router-dom';
import { RequireAuth, RequireGuest } from '@/app/guards';
import { AppShell } from '@/components/layout/AppShell';
import { LoginPage } from '@/modules/auth/pages/LoginPage';
import { VerifyOtpPage } from '@/modules/auth/pages/VerifyOtpPage';
import { HomePage } from '@/modules/home/pages/HomePage';

/**
 * Wave 0 routes. The shell wave turns this list into the permission-aware route table from
 * `src/routes/menu.ts`; Wave 2 adds `/dashboard`, `/kam` and `/operations`.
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
    ],
  },
  { path: '*', element: <Navigate to="/" replace /> },
]);
