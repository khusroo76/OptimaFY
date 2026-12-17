import { render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ErrorBoundary } from '@/components/ErrorBoundary';

/** FR-15: a failed screen shows the shared result with a reload button instead of a blank page. */

function Bomb(): never {
  throw new Error('screen exploded');
}

describe('ErrorBoundary', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('renders its children while nothing throws', () => {
    render(
      <ErrorBoundary>
        <div>Healthy screen</div>
      </ErrorBoundary>,
    );

    expect(screen.getByText('Healthy screen')).toBeInTheDocument();
  });

  it('replaces a failed screen with the shared result and a reload button', () => {
    const logged = vi.spyOn(console, 'error').mockImplementation(() => undefined);

    render(
      <ErrorBoundary>
        <Bomb />
      </ErrorBoundary>,
    );

    expect(screen.getByText('This screen hit an unexpected error')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reload' })).toBeInTheDocument();
    expect(screen.queryByText('Healthy screen')).toBeNull();
    expect(logged).toHaveBeenCalled();
  });
});
