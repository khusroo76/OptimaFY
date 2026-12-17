import { describe, expect, it } from 'vitest';
import { landingPathFor, plannedLandingFor } from '@/app/landing';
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
  it('only returns routes that exist in this build', () => {
    const admin = staff({ roleCodes: ['admin'], permissions: ['clients.reports.read'] });
    expect(plannedLandingFor(admin)).toBe('/dashboard');
    expect(landingPathFor(admin)).toBe('/home');
  });

  it('keeps /home for a role that maps there', () => {
    expect(landingPathFor(staff({ roleCodes: ['auditor'] }))).toBe('/home');
  });
});
