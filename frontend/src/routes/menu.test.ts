import { describe, expect, it } from 'vitest';
import {
  MENU,
  breadcrumbTrail,
  canOpen,
  menuItemFor,
  menuPaths,
  menuPermissionFor,
  visibleMenu,
} from '@/routes/menu';
import type { SignInUser } from '@/types/api';

/**
 * The menu tree is the single source for the sidebar, the breadcrumbs and the router's 403 guard
 * (FR-10), so these tests pin the pure lookups rather than the React shell that renders them.
 */

function staff(overrides: Partial<SignInUser> = {}): SignInUser {
  return {
    userId: 'u-1',
    userType: 'Internal',
    isSuperAdmin: false,
    employeeCode: 'EMP-1001',
    employeeName: 'Nadia Admin',
    roleCodes: [],
    permissions: [],
    orgUnitId: null,
    ...overrides,
  };
}

/** One entry by path, wherever its section sits — section order is not what these tests pin. */
function entry(path: string) {
  for (const section of MENU) {
    const found = section.items.find((item) => item.path === path);
    if (found) return found;
  }
  return undefined;
}

describe('MENU', () => {
  it('declares every route exactly once across all sections', () => {
    const paths = MENU.flatMap((section) => section.items.map((item) => item.path));

    expect(paths).toContain('/home');
    expect(paths).toContain('/clients');
    expect(paths).toContain('/dashboard');
    expect(paths).toContain('/kam');
    expect(paths).toContain('/operations');
    expect(new Set(paths).size).toBe(paths.length);
  });
});

describe('canOpen', () => {
  it('refuses an anonymous visitor even for a permission-less entry', () => {
    const operations = entry('/operations');

    expect(operations).toBeDefined();
    expect(canOpen(null, operations!)).toBe(false);
  });

  it('opens a permission-less entry to any signed-in staff member', () => {
    const operations = entry('/operations');

    expect(canOpen(staff({ permissions: [] }), operations!)).toBe(true);
  });

  it('requires the exact permission code, and lets a super admin through without it', () => {
    const dashboard = entry('/dashboard');

    expect(dashboard?.permission).toBe('clients.reports.read');
    expect(canOpen(staff({ permissions: [] }), dashboard!)).toBe(false);
    expect(canOpen(staff({ permissions: ['clients.read'] }), dashboard!)).toBe(false);
    expect(canOpen(staff({ permissions: ['clients.reports.read'] }), dashboard!)).toBe(true);
    expect(canOpen(staff({ isSuperAdmin: true, permissions: [] }), dashboard!)).toBe(true);
  });

  it('gates the client list on clients.read', () => {
    const clients = entry('/clients');

    expect(clients?.permission).toBe('clients.read');
    expect(canOpen(staff({ permissions: [] }), clients!)).toBe(false);
    expect(canOpen(staff({ permissions: ['clients.read'] }), clients!)).toBe(true);
    expect(canOpen(staff({ isSuperAdmin: true, permissions: [] }), clients!)).toBe(true);
  });
});

describe('visibleMenu', () => {
  it('keeps only the readable entries and drops sections left empty', () => {
    const sections = visibleMenu(staff({ permissions: ['clients.read'] }));

    expect(sections.map((section) => section.key)).toEqual(['overview', 'clients', 'dashboards']);
    expect(sections[2]?.items.map((item) => item.path)).toEqual(['/kam', '/operations']);
  });

  it('drops every section for an anonymous visitor because nothing is readable', () => {
    expect(visibleMenu(null)).toEqual([]);
  });

  it('shows every entry to a super admin', () => {
    const sections = visibleMenu(staff({ isSuperAdmin: true, permissions: [] }));

    expect(sections.flatMap((section) => section.items.map((item) => item.path))).toEqual([
      '/home',
      '/clients',
      '/dashboard',
      '/kam',
      '/operations',
    ]);
  });
});

describe('menuPaths', () => {
  it('lists the readable paths in menu order', () => {
    expect(menuPaths(staff({ permissions: [] }))).toEqual(['/home', '/operations']);
  });

  it('adds the permission-gated boards once the codes are held', () => {
    expect(menuPaths(staff({ permissions: ['clients.read', 'clients.reports.read'] }))).toEqual([
      '/home',
      '/clients',
      '/dashboard',
      '/kam',
      '/operations',
    ]);
  });
});

describe('menuItemFor', () => {
  it('resolves an exact path to its section and entry', () => {
    const match = menuItemFor('/kam');

    expect(match?.section.key).toBe('dashboards');
    expect(match?.item.path).toBe('/kam');
  });

  it('resolves a nested path to its parent entry on a segment boundary', () => {
    expect(menuItemFor('/dashboard/clients/c-1')?.item.path).toBe('/dashboard');
    expect(menuItemFor('/kam/queue')?.item.path).toBe('/kam');
  });

  it('resolves the Wave 3 workspace and wizard under the /clients entry', () => {
    expect(menuItemFor('/clients')?.item.path).toBe('/clients');
    expect(menuItemFor('/clients/new')?.item.path).toBe('/clients');
    expect(menuItemFor('/clients/8d1f0f8c-0c53-4c4c-9a11-5c2f2a1c0c11')?.item.path).toBe('/clients');
  });

  it('does not match a path that only shares a prefix without a segment boundary', () => {
    expect(menuItemFor('/homework')).toBeUndefined();
    expect(menuItemFor('/dashboardx')).toBeUndefined();
  });

  it('returns nothing for an unlisted path', () => {
    expect(menuItemFor('/reports')).toBeUndefined();
  });
});

describe('menuPermissionFor', () => {
  it('reads the guard permission off the matched entry', () => {
    expect(menuPermissionFor('/dashboard')).toBe('clients.reports.read');
    expect(menuPermissionFor('/dashboard/clients/c-1')).toBe('clients.reports.read');
    expect(menuPermissionFor('/kam')).toBe('clients.read');
  });

  it('lets the client workspace inherit clients.read from its parent entry', () => {
    expect(menuPermissionFor('/clients')).toBe('clients.read');
    expect(menuPermissionFor('/clients/c-1')).toBe('clients.read');
    // The router keeps the wizard stricter (clients.write) on top of this inherited read code.
    expect(menuPermissionFor('/clients/new')).toBe('clients.read');
  });

  it('returns nothing when the matched entry carries no code or the path is unlisted', () => {
    expect(menuPermissionFor('/operations')).toBeUndefined();
    expect(menuPermissionFor('/home')).toBeUndefined();
    expect(menuPermissionFor('/reports')).toBeUndefined();
  });
});

describe('breadcrumbTrail', () => {
  it('reads Home alone on the home page', () => {
    expect(breadcrumbTrail('/home')).toEqual([{ labelKey: 'nav.home' }]);
  });

  it('reads Home › Section › Entry, linking only the ancestors', () => {
    const trail = breadcrumbTrail('/kam');

    expect(trail).toEqual([
      { labelKey: 'nav.home', path: '/home' },
      { labelKey: 'nav.sections.dashboards', path: undefined },
      { labelKey: 'nav.kam', path: undefined },
    ]);
  });

  it('turns the entry into a link when the current page is nested below it', () => {
    const trail = breadcrumbTrail('/dashboard/clients/c-1');

    expect(trail[2]).toEqual({ labelKey: 'nav.dashboard', path: '/dashboard' });
  });

  it('falls back to Home for a path the menu does not list', () => {
    expect(breadcrumbTrail('/reports')).toEqual([{ labelKey: 'nav.home', path: '/home' }]);
  });
});
