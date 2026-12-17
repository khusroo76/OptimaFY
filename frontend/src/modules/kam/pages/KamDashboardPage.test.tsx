import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { KamDashboardPage } from '@/modules/kam/pages/KamDashboardPage';
import { coreApi } from '@/services/coreApi';
import type { OnboardingReport } from '@/types/api';

const permissions = new Set<string>();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ can: (permission: string) => permissions.has(permission) }),
}));

vi.mock('@/services/coreApi', () => ({
  coreApi: { onboardingReport: vi.fn(), clients: vi.fn(), audit: vi.fn(), users: vi.fn() },
}));

const onboardingReport = vi.mocked(coreApi.onboardingReport);

const report: OnboardingReport = {
  draft: 4,
  submitted: 2,
  rejected: 1,
  approved: 10,
  published: 7,
  total: 24,
  awaitingReview: 6,
  liveWithUnpublishedChanges: 3,
  activePackages: 18,
  pricedCurrencies: 5,
};

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={queryClient}>
      <KamDashboardPage />
    </QueryClientProvider>,
  );
}

describe('KamDashboardPage', () => {
  beforeEach(() => {
    permissions.clear();
    onboardingReport.mockReset();
  });

  it('shows the org-wide report counts and names the B3 scoping gap', async () => {
    permissions.add('clients.reports.read');
    onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
    renderPage();

    const review = await screen.findByRole('group', { name: 'Awaiting my review' });
    expect(await within(review).findByText('6')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Approved — configuration pending' })).getByText('3')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Published clients' })).getByText('7')).toBeInTheDocument();
    expect(screen.getAllByText('B3').length).toBeGreaterThan(0);
    expect(onboardingReport).toHaveBeenCalledTimes(1);
  });

  it('leaves the tiles without an endpoint empty instead of inventing numbers', async () => {
    permissions.add('clients.reports.read');
    onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
    renderPage();

    const packages = await screen.findByRole('group', { name: 'Packages incomplete' });
    expect(await within(packages).findByText('—')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Pricing incomplete' })).getByText('—')).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Ready for publication' })).getByText('—')).toBeInTheDocument();
  });

  it('names the missing queue and trail instead of rendering sample rows', async () => {
    permissions.add('clients.reports.read');
    onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
    renderPage();

    expect(await screen.findByText('My review queue')).toBeInTheDocument();
    expect(screen.getByText(/needs a per-KAM review-queue endpoint/)).toBeInTheDocument();
    expect(screen.getByText('Recently actioned by me')).toBeInTheDocument();
    expect(screen.getByText(/cross-client "by me" trail is not exposed yet/)).toBeInTheDocument();
    expect(screen.queryByText('Sample')).toBeNull();
  });

  it('never requests the report without clients.reports.read', async () => {
    onboardingReport.mockResolvedValue({ data: report, message: 'OK' });
    renderPage();

    const review = await screen.findByRole('group', { name: 'Awaiting my review' });
    expect(await within(review).findByText('Not available for your role')).toBeInTheDocument();
    expect(onboardingReport).not.toHaveBeenCalled();
  });
});
