import { Tag } from 'antd';
import type { CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';

/** The wire enums `StatusTag` knows how to colour and label (all serialised by name). */
export type StatusKind = 'client' | 'onboarding' | 'configuration' | 'caseStage' | 'caseStatus' | 'insufficiency' | 'band';

/** Traffic-light colour per known wire value. */
const COLORS: Record<StatusKind, Record<string, string>> = {
  client: { Active: 'green', Inactive: 'default' },
  // The onboarding ladder is a second axis next to Client.Status — never rendered as one (FR-CL-06).
  onboarding: {
    Draft: 'default',
    Submitted: 'processing',
    Rejected: 'red',
    Approved: 'cyan',
    Published: 'green',
  },
  // Client configuration rows, workflow definitions, packages and personal-data fields.
  configuration: { Active: 'green', Draft: 'gold', Published: 'green', Retired: 'default' },
  caseStage: {
    Submitted: 'blue',
    InProgress: 'processing',
    Pending: 'gold',
    UnderReview: 'purple',
    Sufficient: 'cyan',
    Finalised: 'green',
    HandedToQa: 'orange',
    Cancelled: 'default',
  },
  caseStatus: {
    None: 'default',
    AgentReview: 'processing',
    ParallelChecksRunning: 'processing',
    AggregationPending: 'gold',
    Aggregated: 'cyan',
    InsufficiencyIdentified: 'gold',
    RaisedToApplicant: 'gold',
    FollowUp1Issued: 'gold',
    FollowUp2Issued: 'gold',
    ResponseReceived: 'processing',
    Resolved: 'green',
    Returned: 'default',
    FulfilmentUnsuccessful: 'red',
    CorrectionsReceived: 'processing',
    AwaitingFinalisation: 'cyan',
    ClientDeactivated: 'default',
  },
  insufficiency: {
    Identified: 'gold',
    RaisedToApplicant: 'gold',
    FollowUp1Issued: 'gold',
    FollowUp2Issued: 'gold',
    ResponseReceived: 'processing',
    Resolved: 'green',
    Returned: 'default',
    FulfilmentUnsuccessful: 'red',
    HandedToQa: 'orange',
  },
  band: { Green: 'green', Amber: 'gold', Red: 'red', Purple: 'purple', Black: 'default' },
};

/**
 * One enum tag for every screen (FR-13, convention "labels, not codes"): the wire value picks a
 * colour and its `status.<kind>.<value>` copy, so `InProgress` reads "In progress" in English and
 * its Arabic label in Arabic. A value the label map does not know yet falls back to the raw code —
 * the only label we actually have for an unmapped enum — and never invents a translation.
 */
export function StatusTag({ kind, value, style }: { kind: StatusKind; value?: string | null; style?: CSSProperties }) {
  const { t } = useTranslation();

  if (!value) return <span>—</span>;

  return (
    <Tag color={COLORS[kind][value] ?? 'default'} style={{ marginInlineEnd: 0, ...style }}>
      {t(`status.${kind}.${value}`, { defaultValue: value })}
    </Tag>
  );
}
