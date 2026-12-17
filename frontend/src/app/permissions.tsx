import type { ReactNode } from 'react';
import { useAuth } from '@/app/AuthProvider';

/**
 * Hook wrapper around `useAuth().can()` (FR-12). Same rule as the provider: a super admin passes
 * every gate, everyone else needs the exact permission code the host enforces.
 */
export function useCan(permission: string): boolean {
  const { can } = useAuth();
  return can(permission);
}

/**
 * Render `children` only when the signed-in user holds `permission`, otherwise `fallback` (nothing
 * by default). For tiles and buttons — a route still uses `<RequirePermission>` so a deep link
 * shows the shared notice instead of an empty screen.
 */
export function Can({
  permission,
  fallback = null,
  children,
}: {
  permission: string;
  fallback?: ReactNode;
  children: ReactNode;
}) {
  return <>{useCan(permission) ? children : fallback}</>;
}
