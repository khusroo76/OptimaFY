/**
 * The authoring contract for a workflow body, mirrored from
 * `OptimumCore/Application/Definitions/WorkflowDefinitionRules.cs` (FR-CL-13). The host stays the
 * authority — this copy only catches the mistake before the request goes out, so the author is not
 * told "no" by a round-trip.
 * <p>
 * A body is a JSON object with an `activities` array of 1 … 200 entries; every entry is an object
 * whose `type` (short or export form, e.g. `Sequence` or `Elsa.Activities.Sequence, Elsa.Core`)
 * names an activity in the pinned vocabulary, and an `id` present twice is refused.
 */

/** The activities an authored workflow may use — `WorkflowDefinitionRules.AllowedActivityTypes`. */
export const WORKFLOW_ACTIVITY_TYPES = [
  'Sequence',
  'Flowchart',
  'If',
  'Switch',
  'ForEach',
  'While',
  'Parallel',
  'Fork',
  'Join',
  'Delay',
  'WriteLine',
  'CallOptimaFyEndpointActivity',
  'SendAttemptNotificationActivity',
] as const;

export const MAX_WORKFLOW_ACTIVITIES = 200;
export const MAX_WORKFLOW_BYTES = 256 * 1024;

/** The validated shape the host answers with (`WorkflowShape`). */
export interface WorkflowShape {
  activityCount: number;
  activityTypes: string[];
}

/** Why a body was refused. Each code is an i18n leaf under `clients.workflow.issues`. */
export type WorkflowIssueCode =
  | 'empty'
  | 'tooLarge'
  | 'invalidJson'
  | 'notObject'
  | 'noActivities'
  | 'tooManyActivities'
  | 'activityNotObject'
  | 'missingType'
  | 'unknownType'
  | 'duplicateId';

export interface WorkflowIssue {
  code: WorkflowIssueCode;
  /** 1-based position in `activities`, when the issue belongs to one entry. */
  index?: number;
  /** The offending value (activity type or id). */
  value?: string;
  /** Server parser message for `invalidJson`. */
  detail?: string;
}

export type WorkflowBodyCheck = { ok: true; shape: WorkflowShape } | { ok: false; issues: WorkflowIssue[] };

/** `WorkflowDefinitionRules.SimpleName`: strip the assembly and namespace qualifier. */
export function simpleActivityName(type: string): string {
  let value = type.trim();
  const comma = value.indexOf(',');
  if (comma >= 0) value = value.slice(0, comma).trim();
  const dot = value.lastIndexOf('.');
  if (dot >= 0 && dot < value.length - 1) value = value.slice(dot + 1).trim();
  return value;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** Validate a workflow body against the host's authoring rules. */
export function validateWorkflowJson(raw: string): WorkflowBodyCheck {
  if (!raw || raw.trim() === '') return { ok: false, issues: [{ code: 'empty' }] };

  if (new TextEncoder().encode(raw).length > MAX_WORKFLOW_BYTES) {
    return { ok: false, issues: [{ code: 'tooLarge' }] };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch (error) {
    return {
      ok: false,
      issues: [{ code: 'invalidJson', detail: error instanceof Error ? error.message : undefined }],
    };
  }

  if (!isRecord(parsed) || !Array.isArray(parsed.activities)) {
    return { ok: false, issues: [{ code: 'notObject' }] };
  }

  const activities = parsed.activities;
  if (activities.length === 0) return { ok: false, issues: [{ code: 'noActivities' }] };
  if (activities.length > MAX_WORKFLOW_ACTIVITIES) {
    return { ok: false, issues: [{ code: 'tooManyActivities' }] };
  }

  const allowed = new Set<string>(WORKFLOW_ACTIVITY_TYPES);
  const ids = new Set<string>();
  const issues: WorkflowIssue[] = [];
  const activityTypes: string[] = [];

  activities.forEach((entry, position) => {
    const index = position + 1;
    if (!isRecord(entry)) {
      issues.push({ code: 'activityNotObject', index });
      return;
    }

    const rawType = typeof entry.type === 'string' ? entry.type : '';
    const type = simpleActivityName(rawType);
    if (type.length === 0) {
      issues.push({ code: 'missingType', index });
      return;
    }
    if (!allowed.has(type)) {
      issues.push({ code: 'unknownType', index, value: type });
      return;
    }

    if (typeof entry.id === 'string') {
      if (ids.has(entry.id)) {
        issues.push({ code: 'duplicateId', index, value: entry.id });
        return;
      }
      ids.add(entry.id);
    }

    activityTypes.push(type);
  });

  if (issues.length > 0) return { ok: false, issues };

  return { ok: true, shape: { activityCount: activities.length, activityTypes } };
}

/** The starter document the composer opens with: a valid two-activity body. */
export function starterWorkflowJson(): string {
  return JSON.stringify(
    {
      activities: [
        { id: 'start', type: 'Sequence', activities: [] },
        { id: 'notify', type: 'SendAttemptNotificationActivity' },
      ],
    },
    null,
    2,
  );
}
