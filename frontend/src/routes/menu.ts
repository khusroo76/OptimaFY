import type { LucideIcon } from 'lucide-react';
import { Activity, Building2, Home, LayoutDashboard, Users } from 'lucide-react';
import type { SignInUser } from '@/types/api';

/**
 * The one menu tree (FR-10). A route, its label and its required permission are declared here and
 * nowhere else: the sidebar, the breadcrumbs and the router's 403 guard all read this file.
 */
export interface MenuItem {
  /** Route path — also the unique key of the entry and of its `<Menu>` item. */
  path: string;
  /** i18n key for the entry label. */
  labelKey: string;
  icon: LucideIcon;
  /**
   * Permission code the route guard requires. Absent means "any signed-in staff member": the entry
   * is visible to every signed-in user and the route carries no `<RequirePermission>`.
   */
  permission?: string;
}

export interface MenuSection {
  key: string;
  labelKey: string;
  items: readonly MenuItem[];
}

export interface MenuMatch {
  section: MenuSection;
  item: MenuItem;
}

export interface Breadcrumb {
  labelKey: string;
  /** Absent on the current page and on sections (a section is not a page). */
  path?: string;
}

export const MENU: readonly MenuSection[] = [
  {
    key: 'overview',
    labelKey: 'nav.sections.overview',
    items: [{ path: '/home', labelKey: 'nav.home', icon: Home }],
  },
  {
    key: 'clients',
    labelKey: 'nav.sections.clients',
    items: [{ path: '/clients', labelKey: 'nav.clients', icon: Building2, permission: 'clients.read' }],
  },
  {
    key: 'dashboards',
    labelKey: 'nav.sections.dashboards',
    items: [
      { path: '/dashboard', labelKey: 'nav.dashboard', icon: LayoutDashboard, permission: 'clients.reports.read' },
      { path: '/kam', labelKey: 'nav.kam', icon: Users, permission: 'clients.read' },
      { path: '/operations', labelKey: 'nav.operations', icon: Activity },
    ],
  },
];

/**
 * Whether `user` may open a menu entry. Super admins pass every gate; everyone else needs the
 * entry's permission code. An entry with no code is open to every signed-in staff member.
 */
export function canOpen(user: SignInUser | null, item: MenuItem): boolean {
  if (!user) return false;
  if (!item.permission) return true;
  return user.isSuperAdmin || user.permissions.includes(item.permission);
}

/** The sections and entries a user may read; a section with no readable entry is dropped whole. */
export function visibleMenu(user: SignInUser | null): MenuSection[] {
  return MENU.map((section) => ({
    ...section,
    items: section.items.filter((item) => canOpen(user, item)),
  })).filter((section) => section.items.length > 0);
}

/** Flat list of the visible route paths in menu order (`navPathsFor` reads this). */
export function menuPaths(user: SignInUser | null): string[] {
  return visibleMenu(user).flatMap((section) => section.items.map((item) => item.path));
}

function matches(item: MenuItem, pathname: string): boolean {
  return pathname === item.path || pathname.startsWith(`${item.path}/`);
}

/**
 * The menu entry for a pathname. The longest match on a segment boundary wins, so a nested route
 * (`/dashboard/…`, a Wave 3 screen) still resolves to its parent entry for the sidebar, the
 * breadcrumb and the 403 guard.
 */
export function menuItemFor(pathname: string): MenuMatch | undefined {
  let best: MenuMatch | undefined;

  for (const section of MENU) {
    for (const item of section.items) {
      if (!matches(item, pathname)) continue;
      if (!best || item.path.length > best.item.path.length) best = { section, item };
    }
  }

  return best;
}

/** The permission the route guard needs for `pathname`; `undefined` = any signed-in staff member. */
export function menuPermissionFor(pathname: string): string | undefined {
  return menuItemFor(pathname)?.item.permission;
}

/**
 * Breadcrumb trail for a pathname: Home › Section › Entry. The current page carries no `path`;
 * an ancestor entry (a nested route) does, so that crumb stays a link.
 */
export function breadcrumbTrail(pathname: string): Breadcrumb[] {
  const match = menuItemFor(pathname);
  if (!match) return [{ labelKey: 'nav.home', path: '/home' }];
  if (match.item.path === '/home') return [{ labelKey: 'nav.home' }];

  return [
    { labelKey: 'nav.home', path: '/home' },
    { labelKey: match.section.labelKey },
    { labelKey: match.item.labelKey, path: pathname === match.item.path ? undefined : match.item.path },
  ];
}
