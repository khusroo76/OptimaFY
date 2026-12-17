import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AdminDashboardPage } from '@/modules/dashboard/pages/AdminDashboardPage';
import { coreApi } from '@/services/coreApi';
import { ApiError } from '@/services/http';
import type { AuditEntry, ClientListRow, OnboardingReport, V1Page } from '@/types/api';

/** Permissions the fake signed-in user holds; each test seeds just what it needs. */
const permissions = new Set<string>();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => permissions.has(permission) }),
}));

vi.mock('@/services/coreApi', () => ({
  coreApi: {
    onboardingReport: vi.fn(),
    clients: vi.fn(),
    audit: vi.fn(),
  },
}));

const onboardingReport = vi.mocked(coreApi.onboardingReport);
const clients = vi.mocked(coreApi.clients);
const audit = vi.mocked(coreApi.audit);

const report: OnboardingReport = {
  draft: 4,
  submitted: 2,
  rejected: 1,
  approved: 10,
  published: 7,
  total: 24,
  awaitingReview: 2,
  liveWithUnpublishedChanges: 3,
  activePackages: 18,
  pricedCurrencies: 5,
};

const clientsPage: V1Page<ClientListRow> = {
  items: [
    {
      id: 'c-1',
      clientCode: 'CL-0001',
      clientNameEn: 'Arab National Bank',
      clientNameAr: 'البنك العربي الوطني',
      status: 'Active',
      kamAgentId: 'u-2',
      kamName: 'Rami KAM',
      countryCode: 'SA',
      updatedAt: '2026-12-10T09:30:00.000Z',
    },
  ],
  pagination: { pageNumber: 1, pageSize: 5, totalRecords: 1, totalPages: 1 },
};

const auditPage: V1Page<AuditEntry> = {
  items: [
    {
      id: 'a-1',
      occurredAt: '2026-12-16T08:00:00.000Z',
      actorName: 'Nadia Admin',
      action: 'client.published',
      entityType: 'Client',
      summary: 'Published Al Rajhi Bank configuration',
    },
  ],
  pagination: { pageNumber: 1, pageSize: 8, totalRecords: 1, totalPages: 1 },
};

function grant(...codes: string[]): void {
  permissions.clear();
  for (const code of codes) permissions.add(code);
}

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <AdminDashboardPage />
    </QueryClientProvider>,
  );
}

function seedHappyPath(): void {
  grant('clients.reports.read', 'clients.read', 'audit.read');
  onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
  clients.mockResolvedValue({ data: clientsPage, message: 'OK' });
  audit.mockResolvedValue({ data: auditPage, message: 'OK' });
}

describe('AdminDashboardPage', () => {
  beforeEach(() => {
    // Braced body on purpose: returning the mock makes Vitest treat it as hook teardown and call it.
    onboardingReport.mockReset();
    clients.mockReset();
    audit.mockReset();
  });

  it('shows every KPI tile from the live onboarding report', async () => {
    seedHappyPath();
    renderPage();

    const total = await screen.findByRole('group', { name: 'Clients on record' });
    expect(await within(total).findByText('24')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Draft clients' })).getByText('4')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Awaiting KAM review' })).getByText('2')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Rejected clients' })).getByText('1')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Approved clients' })).getByText('10')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Published clients' })).getByText('7')).toBeInTheDocument();
    expect(
      within(screen.getByRole('group', { name: 'Published with pending changes' })).getByText('3'),
    ).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Active packages' })).getByText('18')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Priced currencies' })).getByText('5')).toBeInTheDocument();
    expect(onboardingReport).toHaveBeenCalledTimes(1);
  });

  it('renders the breakdown and pending counts from the same report', async () => {
    seedHappyPath();
    renderPage();

    expect(await screen.findByText('10 of 24')).toBeInTheDocument();
    expect(screen.getByText('7 of 24')).toBeInTheDocument();
    expect(screen.getByText('4 of 24')).toBeInTheDocument();
    // FR-DA-09: four counted lines plus the named gap for the per-client list.
    expect(screen.getByText('Drafts not submitted')).toBeInTheDocument();
    expect(screen.getAllByText('B3/B4').length).toBeGreaterThan(0);
  });

  it('asks for the five most recently updated clients and renders the rows', async () => {
    seedHappyPath();
    renderPage();

    expect(await screen.findByText('Arab National Bank')).toBeInTheDocument();
    expect(clients).toHaveBeenCalledWith({ sort: 'updatedAt', direction: 'desc', pageSize: 5 });
    expect(screen.getByText('CL-0001')).toBeInTheDocument();
    expect(screen.getByText('Rami KAM')).toBeInTheDocument();
    expect(screen.getByText('SA')).toBeInTheDocument();
    expect(screen.getByText('Active')).toBeInTheDocument();
    expect(screen.getAllByText('B4').length).toBeGreaterThan(0);
  });

  it('shows the activity feed to readers of the audit log', async () => {
    seedHappyPath();
    renderPage();

    expect(await screen.findByText('Published Al Rajhi Bank configuration')).toBeInTheDocument();
    expect(audit).toHaveBeenCalledWith({ pageSize: 8 });
    expect(screen.getByText('Nadia Admin')).toBeInTheDocument();
  });

  it('never requests activity without audit.read', async () => {
    grant('clients.reports.read', 'clients.read');
    onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
    clients.mockResolvedValue({ data: clientsPage, message: 'OK' });
    audit.mockResolvedValue({ data: auditPage, message: 'OK' });
    renderPage();

    await screen.findByRole('group', { name: 'Clients on record' });
    expect(audit).not.toHaveBeenCalled();
    expect(screen.getAllByText('Not available for your role').length).toBeGreaterThan(0);
  });

  it('gates the quick actions on clients.write and users.write', async () => {
    seedHappyPath();
    permissions.add('clients.write');
    permissions.add('users.write');
    renderPage();

    expect(await screen.findByRole('button', { name: 'Add client' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Onboard client' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Invite user' })).toBeDisabled();
  });

  it('hides quick actions a role may not use', async () => {
    seedHappyPath();
    renderPage();

    await screen.findByRole('group', { name: 'Clients on record' });
    expect(screen.queryByRole('button', { name: 'Add client' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Invite user' })).toBeNull();
  });

  it('surfaces a refused report as the shared notice instead of showing numbers', async () => {
    grant('clients.reports.read', 'clients.read');
    onboardingReport.mockRejectedValue(new ApiError(403, 'forbidden', 'Forbidden'));
    clients.mockResolvedValue({ data: clientsPage, message: 'OK' });
    audit.mockResolvedValue({ data: auditPage, message: 'OK' });
    renderPage();

    expect((await screen.findAllByText('Not available for your role')).length).toBeGreaterThan(0);
    expect(screen.queryByText('24')).toBeNull();
  });

});

