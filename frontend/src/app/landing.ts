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

/**
 * Routes that exist in this build. Wave 0 shipped `/home`; Wave 2 ships the three dashboards, so a
 * sign-in can finally land where the role map says it should.
 */
export const SHIPPED_LANDINGS: ReadonlySet<string> = new Set(['/home', '/dashboard', '/kam', '/operations']);

export function landingPathFor(user: SignInUser): string {
  const planned = plannedLandingFor(user);
  return SHIPPED_LANDINGS.has(planned) ? planned : '/home';
}

/** Fixed order of the shell navigation, independent of the role map's decision. */
const NAV_ORDER = ['/home', '/dashboard', '/kam', '/operations'] as const;

/**
 * The shell navigation: Home plus the dashboards this user may open. Built from the same role map
 * as the landing (so the two can never disagree) and filtered through SHIPPED_LANDINGS (so a menu
 * entry never points at a route this build does not register).
 */
export function navPathsFor(user: SignInUser): string[] {
  const has = (permission: string) => user.isSuperAdmin || user.permissions.includes(permission);
  const allowed = new Set<string>(['/home']);

  const landing = plannedLandingFor(user);
  if (landing !== '/home') allowed.add(landing);

  if (user.isSuperAdmin || user.roleCodes.includes('admin')) {
    if (has('clients.reports.read')) allowed.add('/dashboard');
    allowed.add('/kam');
    allowed.add('/operations');
  }
  // Every staff role that reads the client master can open the KAM board; the host still filters rows.
  if (has('clients.read')) allowed.add('/kam');

  return NAV_ORDER.filter((path) => allowed.has(path) && SHIPPED_LANDINGS.has(path));
}
