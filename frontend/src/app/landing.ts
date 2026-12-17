import type { SignInUser } from '@/types/api';

/**
 * The role → landing map of [04 · Login & Dashboards]. Roles are the slugs that actually exist in
 * OptimumCore (`admin`, `key_account_manager`, `team_leader`, `validation_agent`, `imt_agent`, …) —
 * never a slug the backend does not ship (gap B10). Permissions win over role names.
 */
export function plannedLandingFor(user: SignInUser): string {
  const roles = user.roleCodes;
  const has = (permission: string) => user.isSuperAdmin || user.permissions.includes(permission);

  if (user.isSuperAdmin || roles.includes('admin')) {
    return has('clients.reports.read') ? '/dashboard' : '/operations';
  }
  if (roles.includes('key_account_manager')) return '/kam';
  if (roles.includes('team_leader') || roles.includes('validation_agent') || roles.includes('imt_agent')) {
    return '/operations';
  }
  return '/home';
}

/** Routes that exist in this build. Wave 0 ships `/home`; Wave 2 adds `/dashboard`, `/kam`, `/operations`. */
export const SHIPPED_LANDINGS: ReadonlySet<string> = new Set(['/home']);

export function landingPathFor(user: SignInUser): string {
  const planned = plannedLandingFor(user);
  return SHIPPED_LANDINGS.has(planned) ? planned : '/home';
}
