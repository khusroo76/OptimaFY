import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NewClientWizardPage } from '@/modules/clients/pages/NewClientWizardPage';
import { catalogueApi } from '@/services/catalogueApi';
import { clientsApi } from '@/services/clientsApi';
import type {
  CheckDefinitionRow,
  ClientCaseflow,
  ClientOnboarding,
  ClientRecord,
  V1Page,
  WorkflowDefinition,
} from '@/types/api';

const permissions = new Set<string>();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => permissions.has(permission) }),
}));

vi.mock('@/services/clientsApi', () => ({
  clientsApi: { create: vi.fn(), bindCaseflow: vi.fn(), adoptCheck: vi.fn(), submitOnboarding: vi.fn() },
}));

vi.mock('@/services/catalogueApi', () => ({
  catalogueApi: {
    workflowDefinitions: vi.fn(),
    checkDefinitions: vi.fn(),
    countries: vi.fn(),
    currencies: vi.fn(),
  },
}));

const create = vi.mocked(clientsApi.create);
const bind = vi.mocked(clientsApi.bindCaseflow);
const adopt = vi.mocked(clientsApi.adoptCheck);
const submit = vi.mocked(clientsApi.submitOnboarding);
const workflows = vi.mocked(catalogueApi.workflowDefinitions);
const checks = vi.mocked(catalogueApi.checkDefinitions);

const created: ClientRecord = {
  id: 'c-1',
  clientCode: 'ACME-1',
  clientNameEn: 'Acme Insurance',
  clientAddressEn: '10 Main St',
  status: 'Active',
  checkCount: 0,
  createdAt: '2026-01-10T09:00:00Z',
  ready: false,
};

const caseflow: ClientCaseflow = {
  id: 'cf-1',
  definitionId: 'wf-1',
  version: 3,
  latestVersion: 3,
  updateAvailable: false,
  description: 'Onboarding',
  status: 'Active',
  effectiveFrom: '2026-01-10T09:00:00Z',
  createdBy: 'Nadia Admin',
  workflowJson: '{}',
};

const onboarding: ClientOnboarding = {
  clientId: 'c-1',
  clientCode: 'ACME-1',
  onboardingStatus: 'Submitted',
  configurationVersion: 1,
  publishedVersion: 0,
  hasUnpublishedChanges: true,
};

const workflowPage: V1Page<WorkflowDefinition> = {
  items: [
    {
      definitionId: 'wf-1',
      workflowName: 'Onboarding',
      description: 'Default onboarding',
      status: 'Published',
      currentVersion: 3,
      versions: [],
      createdAt: '2026-01-01T09:00:00Z',
    },
  ],
  pagination: { pageNumber: 1, pageSize: 100, totalRecords: 1, totalPages: 1 },
};

const emptyChecks: V1Page<CheckDefinitionRow> = {
  items: [],
  pagination: { pageNumber: 1, pageSize: 100, totalRecords: 0, totalPages: 0 },
};

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <MemoryRouter>
      <QueryClientProvider client={queryClient}>
        <NewClientWizardPage />
      </QueryClientProvider>
    </MemoryRouter>,
  );
}

describe('NewClientWizardPage', () => {
  beforeEach(() => {
    permissions.clear();
    create.mockReset();
    bind.mockReset();
    adopt.mockReset();
    submit.mockReset();
    workflows.mockReset();
    checks.mockReset();
    create.mockResolvedValue({ data: created, message: 'OK' });
    bind.mockResolvedValue({ data: caseflow, message: 'OK' });
    submit.mockResolvedValue({ data: onboarding, message: 'OK' });
    workflows.mockResolvedValue({ data: workflowPage, message: 'OK' });
    checks.mockResolvedValue({ data: emptyChecks, message: 'OK' });
    adopt.mockResolvedValue({ data: {} as never, message: 'OK' });
  });

  it('refuses to leave the first step without a code, a name and an address', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('Client code is required.')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Client code'), 'bad code!');
    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('Use 2 to 40 letters, digits or dashes.')).toBeInTheDocument();
    expect(screen.getByLabelText('Client code')).toBeInTheDocument();
  });

  it('creates the client, binds the chosen workflow and submits when the role may submit', async () => {
    permissions.add('workflows.read');
    permissions.add('clients.caseflow');
    permissions.add('checks.read');
    permissions.add('clients.onboarding.submit');

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText('Client code'), 'ACME-1');
    await user.type(screen.getByLabelText('Name (English)'), 'Acme Insurance');
    await user.type(screen.getByLabelText('Address (English)'), '10 Main St');
    await user.click(screen.getByRole('button', { name: 'Next' }));

    await user.click(await screen.findByRole('button', { name: 'Use this workflow' }));
    await user.click(screen.getByRole('button', { name: 'Next' }));
    await user.click(screen.getByRole('button', { name: 'Next' }));

    expect(await screen.findByText(/Onboarding v3/)).toBeInTheDocument();
    expect(screen.getByText('No checks chosen.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Save and submit' }));

    expect(await screen.findByText('Client created')).toBeInTheDocument();
    expect(create).toHaveBeenCalledWith({
      clientCode: 'ACME-1',
      clientNameEn: 'Acme Insurance',
      clientNameAr: null,
      clientAddressEn: '10 Main St',
      clientAddressAr: null,
      kamAgentId: null,
    });
    expect(bind).toHaveBeenCalledWith('c-1', 'wf-1', 3);
    expect(submit).toHaveBeenCalledWith('c-1');
    expect(screen.getByText(/submitted for review at configuration v1/)).toBeInTheDocument();
  });

  it('keeps Save and submit hidden without clients.onboarding.submit and saves a draft instead', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText('Client code'), 'ACME-2');
    await user.type(screen.getByLabelText('Name (English)'), 'Acme Two');
    await user.type(screen.getByLabelText('Address (English)'), '20 Main St');
    await user.click(screen.getByRole('button', { name: 'Next' }));
    await user.click(screen.getByRole('button', { name: 'Next' }));
    await user.click(screen.getByRole('button', { name: 'Next' }));

    expect(await screen.findByRole('button', { name: 'Save draft' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save and submit' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Save draft' }));

    expect(await screen.findByText('Client created')).toBeInTheDocument();
    expect(create).toHaveBeenCalledTimes(1);
    expect(submit).not.toHaveBeenCalled();
    expect(screen.getByText(/is on the onboarding ladder at configuration v1/)).toBeInTheDocument();
  });
});
