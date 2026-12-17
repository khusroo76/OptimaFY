import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ClientsListPage } from '@/modules/clients/pages/ClientsListPage';
import { clientsApi } from '@/services/clientsApi';
import type { ClientRecord, V1Page } from '@/types/api';

const permissions = new Set<string>();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => permissions.has(permission) }),
}));

vi.mock('@/services/clientsApi', () => ({
  clientsApi: { list: vi.fn(), keyAccountManagers: vi.fn() },
}));

vi.mock('@/services/catalogueApi', () => ({
  catalogueApi: { countries: vi.fn(), currencies: vi.fn() },
}));

const list = vi.mocked(clientsApi.list);
const kams = vi.mocked(clientsApi.keyAccountManagers);

const client: ClientRecord = {
  id: 'c-1',
  clientCode: 'ACME-01',
  clientNameEn: 'Acme Insurance',
  status: 'Active',
  checkCount: 3,
  createdAt: '2026-01-10T09:00:00Z',
  ready: false,
};

const page: V1Page<ClientRecord> = {
  items: [client],
  pagination: { pageNumber: 1, pageSize: 20, totalRecords: 1, totalPages: 1 },
};

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <MemoryRouter>
      <QueryClientProvider client={queryClient}>
        <ClientsListPage />
      </QueryClientProvider>
    </MemoryRouter>,
  );
}

describe('ClientsListPage', () => {
  beforeEach(() => {
    permissions.clear();
    list.mockReset();
    kams.mockReset();
  });

  it('renders the server page and asks for the first page sorted by client code', async () => {
    permissions.add('clients.read');
    list.mockResolvedValue({ data: page, message: 'OK' });
    renderPage();

    expect(await screen.findByText('ACME-01')).toBeInTheDocument();
    expect(screen.getByText('Acme Insurance')).toBeInTheDocument();
    expect(list).toHaveBeenCalledWith(
      expect.objectContaining({ pageNumber: 1, pageSize: 20, sort: 'clientCode', direction: 'asc' }),
    );
  });

  it('renders the onboarding filter disabled and names the B4 gap', async () => {
    permissions.add('clients.read');
    list.mockResolvedValue({ data: page, message: 'OK' });
    renderPage();

    await screen.findByText('ACME-01');
    expect(screen.getAllByText('B4').length).toBeGreaterThan(0);
    expect(screen.getByLabelText('Onboarding status', { selector: 'input' })).toBeDisabled();
  });

  it('keeps the New client action for writers only', async () => {
    permissions.add('clients.read');
    list.mockResolvedValue({ data: page, message: 'OK' });
    const first = renderPage();

    await screen.findByText('ACME-01');
    expect(screen.queryByRole('button', { name: 'New client' })).toBeNull();
    first.unmount();

    permissions.add('clients.write');
    renderPage();
    expect(await screen.findByRole('button', { name: 'New client' })).toBeInTheDocument();
  });

  it('shows the KAM filter only to a role holding clients.kam', async () => {
    permissions.add('clients.read');
    list.mockResolvedValue({ data: page, message: 'OK' });
    kams.mockResolvedValue({
      data: {
        items: [
          {
            agentId: 'a-1',
            employeeCode: 'EMP-1',
            fullName: 'Nadia Admin',
            email: 'n@example.test',
            assignedClients: 2,
            isActive: true,
          },
        ],
        pagination: { pageNumber: 1, pageSize: 100, totalRecords: 1, totalPages: 1 },
      },
      message: 'OK',
    });

    const first = renderPage();
    await screen.findByText('ACME-01');
    expect(screen.queryByLabelText('Key account manager', { selector: 'input' })).toBeNull();
    expect(kams).not.toHaveBeenCalled();
    first.unmount();

    permissions.add('clients.kam');
    renderPage();
    expect(await screen.findByLabelText('Key account manager', { selector: 'input' })).toBeInTheDocument();
    expect(kams).toHaveBeenCalled();
  });

  it('never requests the list without clients.read', async () => {
    renderPage();

    expect(await screen.findByText('No clients match these filters.')).toBeInTheDocument();
    expect(list).not.toHaveBeenCalled();
  });
});
