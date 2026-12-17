import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OperationsDashboardPage } from '@/modules/operations/pages/OperationsDashboardPage';
import { coreApi } from '@/services/coreApi';
import { operationsApi, type CaseListParams, type InsufficiencyListParams } from '@/services/operationsApi';
import type {
  CaseListRow,
  EnginePage,
  InsufficiencyListRow,
  InsufficiencyPage,
  SignInUser,
  StaffListRow,
  V1Page,
} from '@/types/api';

const permissions = new Set<string>();
let currentUser: SignInUser;

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({
    user: currentUser,
    can: (permission: string) => permissions.has(permission),
  }),
}));

vi.mock('@/services/operationsApi', () => ({
  operationsApi: { cases: vi.fn(), insufficiencies: vi.fn() },
}));

vi.mock('@/services/coreApi', () => ({
  coreApi: { onboardingReport: vi.fn(), clients: vi.fn(), audit: vi.fn(), users: vi.fn() },
}));

const cases = vi.mocked(operationsApi.cases);
const insufficiencies = vi.mocked(operationsApi.insufficiencies);
const users = vi.mocked(coreApi.users);

function staff(overrides: Partial<SignInUser> = {}): SignInUser {
  return {
    userId: 'u-9',
    userType: 'Internal',
    isSuperAdmin: false,
    employeeCode: 'EMP-1009',
    employeeName: 'Mona Agent',
    roleCodes: ['validation_agent'],
    permissions: [],
    orgUnitId: null,
    ...overrides,
  };
}

const workCase: CaseListRow = {
  id: 'case-1',
  referenceNumber: 'CASE-2026-0001',
  applicantName: 'Sara Applicant',
  stage: 'InProgress',
  status: 'Open',
  ownerAgentId: 'u-9',
  submittedAt: '2026-12-01T08:00:00.000Z',
};

const pendingCase: CaseListRow = {
  id: 'case-2',
  referenceNumber: 'CASE-2026-0002',
  applicantName: 'Omar Applicant',
  stage: 'Pending',
  status: 'WaitingApplicant',
  submittedAt: '2026-12-02T08:00:00.000Z',
};

const unassignedRow: InsufficiencyListRow = {
  id: 'ins-1',
  referenceNumber: 'CASE-2026-0007',
  applicantName: 'Lina Applicant',
  type: 'MissingDocuments',
  status: 'RaisedToApplicant',
  isOpen: true,
  band: 'Amber',
  raisedAt: '2026-12-05T08:00:00.000Z',
};

const casesPage = (totalCount: number, items: CaseListRow[] = []): EnginePage<CaseListRow> => ({
  items,
  page: 1,
  pageSize: 25,
  totalCount,
  totalPages: 1,
});

const insuffPage = (
  totalCount: number,
  totals: Partial<InsufficiencyPage['totals']> = {},
  items: InsufficiencyListRow[] = [],
): InsufficiencyPage => ({
  items,
  page: 1,
  pageSize: 25,
  totalCount,
  totalPages: 1,
  totals: { total: totalCount, open: totalCount, expired: 0, unassigned: 0, marked: 0, byBand: {}, byStatus: {}, ...totals },
});

const agentRow: StaffListRow = {
  userId: 'u-3',
  employeeCode: 'EMP-2001',
  employeeName: 'Omar Agent',
  roleCodes: ['validation_agent'],
  status: 'Active',
  openCaseload: 7,
};

function seedEngines(): void {
  currentUser = staff();
  permissions.clear();
  permissions.add('users.read');

  cases.mockImplementation(async (params: CaseListParams = {}) => {
    if (params.ownerAgentId) return casesPage(1, [workCase]);
    if (params.stage === 'Pending') return casesPage(5, [pendingCase]);
    if (params.stage === 'InProgress') return casesPage(3);
    if (params.open === false) return casesPage(9);
    return casesPage(12);
  });

  insufficiencies.mockImplementation(async (params: InsufficiencyListParams = {}) => {
    if (params.unassigned) return insuffPage(1, { unassigned: 1, byBand: { Amber: 1 } }, [unassignedRow]);
    if (params.status === 'HandedToQa') return insuffPage(2, { open: 2 });
    return insuffPage(4, { open: 4, expired: 1, unassigned: 1, byBand: { Green: 1, Amber: 2, Red: 1 } });
  });

  users.mockResolvedValue({
    data: {
      items: [agentRow],
      pagination: { pageNumber: 1, pageSize: 50, totalRecords: 1, totalPages: 1 },
    } satisfies V1Page<StaffListRow>,
    message: 'OK',
  });
}

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <OperationsDashboardPage />
    </QueryClientProvider>,
  );
}

describe('OperationsDashboardPage', () => {
  beforeEach(() => {
    cases.mockReset();
    insufficiencies.mockReset();
    users.mockReset();
    permissions.clear();
    currentUser = staff();
  });

  it('composes the case tiles from filtered counts and the insufficiencies tiles from the engine totals', async () => {
    seedEngines();
    renderPage();

    const total = await screen.findByRole('group', { name: 'Total cases' });
    expect(await within(total).findByText('12')).toBeInTheDocument();
    expect(await within(screen.getByRole('group', { name: 'Cases under validation' })).findByText('5')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Verification in progress' })).getByText('3')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Completed cases' })).getByText('9')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Insufficiency pending' })).getByText('4')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Awaiting QA' })).getByText('2')).toBeInTheDocument();

    expect(cases).toHaveBeenCalledWith({ page: 1, pageSize: 1 });
    expect(cases).toHaveBeenCalledWith({ page: 1, pageSize: 1, open: false });
    expect(cases).toHaveBeenCalledWith({ page: 1, pageSize: 1, stage: 'InProgress' });
    expect(cases).toHaveBeenCalledWith({ page: 1, pageSize: 25, stage: 'Pending' });
    expect(cases).toHaveBeenCalledWith({ page: 1, pageSize: 25, open: true, ownerAgentId: 'u-9' });
    expect(insufficiencies).toHaveBeenCalledWith({ page: 1, pageSize: 1, open: true });
    expect(insufficiencies).toHaveBeenCalledWith({ page: 1, pageSize: 1, status: 'HandedToQa' });
  });

  it('renders the my-worklist, waiting-on-applicant and team caseload tables', async () => {
    seedEngines();
    renderPage();

    expect(await screen.findByText('CASE-2026-0001')).toBeInTheDocument();
    expect(screen.getByText('Sara Applicant')).toBeInTheDocument();
    expect(screen.getByText('CASE-2026-0002')).toBeInTheDocument();
    expect(screen.getByText('Omar Applicant')).toBeInTheDocument();
    expect(await screen.findByText('Omar Agent')).toBeInTheDocument();
    expect(screen.getByText('EMP-2001')).toBeInTheDocument();
    expect(users).toHaveBeenCalledWith({ roleCode: 'validation_agent', pageNumber: 1, pageSize: 50 });
  });

  it('shows the SLA band breakdown and the unassigned insufficiencies triage table', async () => {
    seedEngines();
    renderPage();

    expect(await screen.findByText('Lina Applicant')).toBeInTheDocument();
    expect(screen.getByText('MissingDocuments')).toBeInTheDocument();
    expect(insufficiencies).toHaveBeenCalledWith({ page: 1, pageSize: 25, unassigned: true, open: true });

    const slaCard = screen.getByText('SLA pressure by band').closest('.ant-card') as HTMLElement;
    expect(within(slaCard).getByText('Green')).toBeInTheDocument();
    expect(within(slaCard).getByText('Amber')).toBeInTheDocument();
    expect(within(slaCard).getByText('Red')).toBeInTheDocument();
    expect(within(slaCard).getByText('2')).toBeInTheDocument();
  });

  it('skips every case read for a role outside the case desk', async () => {
    seedEngines();
    currentUser = staff({ userId: 'u-5', roleCodes: ['team_leader'], employeeName: 'Tala Leader' });
    renderPage();

    const pending = await screen.findByRole('group', { name: 'Insufficiency pending' });
    expect(await within(pending).findByText('4')).toBeInTheDocument();
    expect(cases).not.toHaveBeenCalled();
    expect(screen.queryByRole('group', { name: 'Total cases' })).toBeNull();
    expect(screen.queryByText('My worklist')).toBeNull();
    expect(screen.getByText(/Case tiles need a case-desk role/)).toBeInTheDocument();
    expect(await screen.findByText('Omar Agent')).toBeInTheDocument();
  });

  it('hides the team caseload without users.read and never requests it', async () => {
    seedEngines();
    permissions.clear();
    renderPage();

    const pending = await screen.findByRole('group', { name: 'Insufficiency pending' });
    expect(await within(pending).findByText('4')).toBeInTheDocument();
    expect(users).not.toHaveBeenCalled();
    expect(screen.getAllByText('Not available for your role').length).toBeGreaterThan(0);
    expect(screen.queryByText('Omar Agent')).toBeNull();
  });
});
