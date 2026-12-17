import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Can, useCan } from '@/app/permissions';

/**
 * FR-12 wrappers. `useAuth` is stubbed with the shipped rule (super admin, or the exact code), so
 * the tests pin the wrappers rather than re-testing the provider.
 */

const permissions = new Set<string>();
let superAdmin = false;

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => superAdmin || permissions.has(permission) }),
}));

function Probe({ permission }: { permission: string }) {
  return <span>{useCan(permission) ? `allowed:${permission}` : `denied:${permission}`}</span>;
}

describe('useCan', () => {
  beforeEach(() => {
    permissions.clear();
    superAdmin = false;
  });

  it('answers true only for a code the user holds', () => {
    permissions.add('clients.read');

    render(<Probe permission="clients.read" />);

    expect(screen.getByText('allowed:clients.read')).toBeInTheDocument();
  });

  it('answers false for a code the user does not hold', () => {
    render(<Probe permission="clients.write" />);

    expect(screen.getByText('denied:clients.write')).toBeInTheDocument();
  });

  it('lets a super admin through every gate', () => {
    superAdmin = true;

    render(<Probe permission="users.write" />);

    expect(screen.getByText('allowed:users.write')).toBeInTheDocument();
  });
});

describe('<Can>', () => {
  beforeEach(() => {
    permissions.clear();
    superAdmin = false;
  });

  it('renders the children when the code is held', () => {
    permissions.add('users.write');

    render(
      <Can permission="users.write">
        <button type="button">New user</button>
      </Can>,
    );

    expect(screen.getByRole('button', { name: 'New user' })).toBeInTheDocument();
  });

  it('renders nothing by default when the code is missing', () => {
    render(
      <Can permission="users.write">
        <button type="button">New user</button>
      </Can>,
    );

    expect(screen.queryByRole('button', { name: 'New user' })).toBeNull();
  });

  it('renders the fallback when one is supplied', () => {
    render(
      <Can permission="clients.reports.read" fallback={<span>Ask the desk</span>}>
        <span>Report</span>
      </Can>,
    );

    expect(screen.getByText('Ask the desk')).toBeInTheDocument();
    expect(screen.queryByText('Report')).toBeNull();
  });
});
