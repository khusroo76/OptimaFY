import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ClientWorkspacePage } from '@/modules/clients/pages/ClientWorkspacePage';
import { clientsApi } from '@/services/clientsApi';
import type {
  ClientAuditEntry,
  ClientConfiguration,
  ClientOnboarding,
  ClientPublication,
  ClientRecord,
  V1Page,
} from '@/types/api';

const permissions = new Set<string>();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => permissions.has(permission) }),
}));

vi.mock('@/services/clientsApi', () => ({
  clientsApi: {
    get: vi.fn(),
    onboarding: vi.fn(),
    onboardingHistory: vi.fn(),
    configuration: vi.fn(),
    publication: vi.fn(),
    counters: vi.fn(),
    packages: vi.fn(),
    personalData: vi.fn(),
    review: vi.fn(),
    audit: vi.fn(),
    keyAccountManagers: vi.fn(),
  },
}));

vi.mock('@/services/catalogueApi', () => ({
  catalogueApi: {
    countries: vi.fn(),
    currencies: vi.fn(),
    workflowDefinitions: vi.fn(),
    checkDefinitions: vi.fn(),
    checkPackages: vi.fn(),
  },
}));

const getClient = vi.mocked(clientsApi.get);
const onboarding = vi.mocked(clientsApi.onboarding);
const history = vi.mocked(clientsApi.onboardingHistory);
const configuration = vi.mocked(clientsApi.configuration);
const publication = vi.mocked(clientsApi.publication);
const review = vi.mocked(clientsApi.review);
const audit = vi.mocked(clientsApi.audit);

const client: ClientRecord = {
  id: 'c-1',
  clientCode: 'ACME-01',
  clientNameEn: 'Acme Insurance',
  clientAddressEn: '10 Main St',
  status: 'Active',
  checkCount: 2,
  createdAt: '2026-01-10T09:00:00Z',
  ready: true,
};

const onboardingRecord: ClientOnboarding = {
  clientId: 'c-1',
  clientCode: 'ACME-01',
  onboardingStatus: 'Draft',
  configurationVersion: 4,
  publishedVersion: 3,
  hasUnpublishedChanges: true,
};

const configurationRecord: ClientConfiguration = {
  client,
  caseflow: null,
  package: null,
  checks: [],
  history: [],
};

const publicationRecord: ClientPublication = {
  clientId: 'c-1',
  clientCode: 'ACME-01',
  publicationNumber: 2,
  configurationVersion: 3,
  fingerprint: 'fp-1',
  publishedBy: 'Nadia Admin',
  publishedAt: '2026-01-10T09:00:00Z',
  snapshotJson: '{"caseflow":{"definitionId":"wf-1"}}',
};

const auditPage: V1Page<ClientAuditEntry> = {
  items: [
    {
      id: 'e-1',
      action: 'client.created',
      entityType: 'Client',
      configurationVersion: 1,
      summary: 'ACME-01 created',
      actorName: 'Nadia Admin',
      occurredAt: '2026-01-10T09:00:00Z',
    },
  ],
  pagination: { pageNumber: 1, pageSize: 20, totalRecords: 1, totalPages: 1 },
};

function renderPage(tab: string) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[`/clients/c-1?tab=${tab}`]}>
        <Routes>
          <Route path="/clients/:clientId" element={<ClientWorkspacePage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('ClientWorkspacePage', () => {
  beforeEach(() => {
    permissions.clear();
    getClient.mockReset();
    onboarding.mockReset();
    history.mockReset();
    configuration.mockReset();
    publication.mockReset();
    review.mockReset();
    audit.mockReset();
    getClient.mockResolvedValue({ data: client, message: 'OK' });
    onboarding.mockResolvedValue({ data: onboardingRecord, message: 'OK' });
    history.mockResolvedValue({ data: [], message: 'OK' });
    configuration.mockResolvedValue({ data: configurationRecord, message: 'OK' });
    publication.mockResolvedValue({ data: publicationRecord, message: 'OK' });
    audit.mockResolvedValue({ data: auditPage, message: 'OK' });
  });

  it('renders the client header, the status tags and all eight tabs', async () => {
    permissions.add('clients.read');
    renderPage('overview');

    expect(await screen.findByText('ACME-01 — Acme Insurance')).toBeInTheDocument();
    expect(screen.getAllByText('Active').length).toBeGreaterThan(0);
    expect(screen.getAllByText('Configuration v4').length).toBeGreaterThan(0);
    expect(screen.getAllByRole('tab')).toHaveLength(8);
    expect(screen.getAllByText('Draft').length).toBeGreaterThan(0);
  });

  it('shows the live snapshot and names the B13 gap on the onboarding tab', async () => {
    permissions.add('clients.read');
    renderPage('onboarding');

    expect(await screen.findByText('fp-1')).toBeInTheDocument();
    expect(screen.getAllByText('B13').length).toBeGreaterThan(0);
    expect(screen.getByText('Review details need the clients.review permission.')).toBeInTheDocument();
    expect(review).not.toHaveBeenCalled();
  });

  it('refuses the audit trail without clientaudit.read and never requests it', async () => {
    permissions.add('clients.read');
    renderPage('audit');

    expect(
      await screen.findByText('The client audit trail needs the clientaudit.read permission.'),
    ).toBeInTheDocument();
    expect(audit).not.toHaveBeenCalled();
  });

  it('reads the audit trail with clientaudit.read and renders its rows', async () => {
    permissions.add('clients.read');
    permissions.add('clientaudit.read');
    renderPage('audit');

    expect(await screen.findByText('ACME-01 created')).toBeInTheDocument();
    expect(audit).toHaveBeenCalledWith(
      'c-1',
      expect.objectContaining({ pageNumber: 1, pageSize: 20 }),
    );
  });
});
