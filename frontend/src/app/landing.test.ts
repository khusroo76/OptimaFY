import { describe, expect, it } from 'vitest';
import { landingPathFor, navPathsFor, plannedLandingFor, SHIPPED_LANDINGS } from '@/app/landing';
import type { SignInUser } from '@/types/api';

function staff(overrides: Partial<SignInUser> = {}): SignInUser {
  return {
    userId: 'u-1',
    userType: 'Internal',
    isSuperAdmin: false,
    employeeCode: 'EMP-1001',
    employeeName: 'Staff Member',
    roleCodes: [],
    permissions: [],
    orgUnitId: null,
    ...overrides,
  };
}

describe('plannedLandingFor', () => {
  it('sends an admin with the reports permission to the admin dashboard', () => {
    expect(plannedLandingFor(staff({ roleCodes: ['admin'], permissions: ['clients.reports.read'] }))).toBe(
      '/dashboard',
    );
  });

  it('sends an admin without the reports permission to operations', () => {
    expect(plannedLandingFor(staff({ roleCodes: ['admin'], permissions: [] }))).toBe('/operations');
    expect(plannedLandingFor(staff({ roleCodes: ['admin'], permissions: ['clients.read'] }))).toBe('/operations');
  });

  it('lets a super admin bypass the permission check', () => {
    expect(plannedLandingFor(staff({ isSuperAdmin: true, roleCodes: [] }))).toBe('/dashboard');
  });

  it('sends a key account manager to /kam', () => {
    expect(plannedLandingFor(staff({ roleCodes: ['key_account_manager'] }))).toBe('/kam');
  });

  it.each(['team_leader', 'validation_agent', 'imt_agent'])('sends %s to /operations', (role) => {
    expect(plannedLandingFor(staff({ roleCodes: [role] }))).toBe('/operations');
  });

  it('falls back to /home for a role without a dashboard', () => {
    expect(plannedLandingFor(staff({ roleCodes: ['auditor'] }))).toBe('/home');
  });
});

describe('landingPathFor', () => {
  it('now lands an admin on the dashboard, because Wave 2 registers that route', () => {
    const admin = staff({ roleCodes: ['admin'], permissions: ['clients.reports.read'] });
    expect(plannedLandingFor(admin)).toBe('/dashboard');
    expect(landingPathFor(admin)).toBe('/dashboard');
  });

  it('keeps /home for a role that maps there', () => {
    expect(landingPathFor(staff({ roleCodes: ['auditor'] }))).toBe('/home');
  });

  it('ships every planned landing of the role map', () => {
    const users = [
      staff({ roleCodes: ['admin'], permissions: ['clients.reports.read'] }),
      staff({ roleCodes: ['admin'], permissions: [] }),
      staff({ roleCodes: ['key_account_manager'] }),
      staff({ roleCodes: ['team_leader'] }),
      staff({ roleCodes: ['validation_agent'] }),
      staff({ roleCodes: ['imt_agent'] }),
    ];

    for (const user of users) {
      const planned = plannedLandingFor(user);
      expect(SHIPPED_LANDINGS.has(planned)).toBe(true);
      expect(landingPathFor(user)).toBe(planned);
    }
  });
});

describe('navPathsFor', () => {
  it('gives an admin with reports access every shipped route in fixed order', () => {
    const admin = staff({ roleCodes: ['admin'], permissions: ['clients.reports.read', 'clients.read'] });
    expect(navPathsFor(admin)).toEqual(['/home', '/clients', '/dashboard', '/kam', '/operations']);
  });

  it('omits the admin dashboard for an admin without the reports permission', () => {
    const admin = staff({ roleCodes: ['admin'], permissions: ['clients.read'] });
    expect(navPathsFor(admin)).toEqual(['/home', '/clients', '/kam', '/operations']);
  });

  it('never offers /dashboard to a key account manager', () => {
    const kam = staff({ roleCodes: ['key_account_manager'], permissions: ['clients.read'] });
    // /operations is the shared desk board (its tiles gate themselves), so it stays open to every role.
    expect(navPathsFor(kam)).toEqual(['/home', '/clients', '/kam', '/operations']);
  });

  it('offers the client list, the KAM board and operations to an operations role that can read clients', () => {
    const leader = staff({ roleCodes: ['team_leader'], permissions: ['clients.read'] });
    expect(navPathsFor(leader)).toEqual(['/home', '/clients', '/kam', '/operations']);
  });

  it('drops /kam for an operations role without clients.read', () => {
    expect(navPathsFor(staff({ roleCodes: ['validation_agent'], permissions: ['lookups.read'] }))).toEqual([
      '/home',
      '/operations',
    ]);
  });

  it('offers every code-free entry to a role with no permission codes', () => {
    // /home and /operations carry no permission in menu.ts, so the menu shows them to every staff member.
    expect(navPathsFor(staff({ roleCodes: ['auditor'] }))).toEqual(['/home', '/operations']);
  });
});
