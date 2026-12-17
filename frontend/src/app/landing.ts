import { MENU, menuPaths } from '@/routes/menu';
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
 * Routes that exist in this build: the paths of the one menu tree (`src/routes/menu.ts`), which is
 * also what the router registers. A landing the menu does not carry can never be reached.
 */
export const SHIPPED_LANDINGS: ReadonlySet<string> = new Set(
  MENU.flatMap((section) => section.items.map((item) => item.path)),
);

export function landingPathFor(user: SignInUser): string {
  const planned = plannedLandingFor(user);
  return SHIPPED_LANDINGS.has(planned) ? planned : '/home';
}

/**
 * The shell navigation for a user: delegate to the one menu tree (FR-10) so the sidebar, the
 * breadcrumbs and the route guards can never disagree. Kept as a path list for callers that only
 * need the routes (the landing tests pin the order and the permission rules).
 */
export function navPathsFor(user: SignInUser): string[] {
  return menuPaths(user).filter((path) => SHIPPED_LANDINGS.has(path));
}
