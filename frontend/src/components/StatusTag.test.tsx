import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { StatusTag } from '@/components/StatusTag';

/**
 * FR-13 "labels, not codes": the wire value picks translated copy, and an enum value the copy map
 * does not know yet shows the raw code rather than an invented label.
 */

describe('StatusTag', () => {
  it('shows the translated label for a known client status', () => {
    render(<StatusTag kind="client" value="Active" />);

    expect(screen.getByText('Active')).toBeInTheDocument();
  });

  it('turns a case stage into its readable label', () => {
    render(<StatusTag kind="caseStage" value="InProgress" />);

    expect(screen.getByText('In progress')).toBeInTheDocument();
    expect(screen.queryByText('InProgress')).toBeNull();
  });

  it('labels a case status and an SLA band', () => {
    render(
      <>
        <StatusTag kind="caseStatus" value="AwaitingFinalisation" />
        <StatusTag kind="band" value="Amber" />
      </>,
    );

    expect(screen.getByText('Awaiting finalisation')).toBeInTheDocument();
    expect(screen.getByText('Amber')).toBeInTheDocument();
  });

  it('falls back to the raw wire value when the kind has no label for it', () => {
    render(<StatusTag kind="caseStage" value="BrandNewStage" />);

    expect(screen.getByText('BrandNewStage')).toBeInTheDocument();
  });

  it('shows an em dash when the value is missing', () => {
    render(<StatusTag kind="insufficiency" value={null} />);

    expect(screen.getByText('—')).toBeInTheDocument();
  });
});
