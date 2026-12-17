import { describe, expect, it } from 'vitest';
import {
  MAX_WORKFLOW_ACTIVITIES,
  simpleActivityName,
  starterWorkflowJson,
  validateWorkflowJson,
} from '@/modules/clients/workflowRules';

/** FR-CL-13: the browser mirror of `WorkflowDefinitionRules`, pinned against the host's vocabulary. */
describe('workflowRules', () => {
  it('accepts the starter template and returns its shape', () => {
    const result = validateWorkflowJson(starterWorkflowJson());

    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.shape.activityCount).toBe(2);
      expect(result.shape.activityTypes).toEqual(['Sequence', 'SendAttemptNotificationActivity']);
    }
  });

  it('reads export-form activity types by their simple name', () => {
    expect(simpleActivityName('Elsa.Activities.Sequence, Elsa.Core')).toBe('Sequence');

    const result = validateWorkflowJson(
      JSON.stringify({ activities: [{ type: 'Elsa.Activities.Sequence, Elsa.Core' }] }),
    );

    expect(result.ok).toBe(true);
    if (result.ok) expect(result.shape.activityTypes).toEqual(['Sequence']);
  });

  it('refuses an empty body before parsing', () => {
    expect(validateWorkflowJson('   ')).toEqual({ ok: false, issues: [{ code: 'empty' }] });
  });

  it('reports a JSON syntax failure with the parser message', () => {
    const result = validateWorkflowJson('{ not json');

    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.issues[0]?.code).toBe('invalidJson');
      expect(result.issues[0]?.detail).toBeTruthy();
    }
  });

  it('refuses a body that is not an object with an activities array', () => {
    expect(validateWorkflowJson('{"name":"x"}')).toEqual({ ok: false, issues: [{ code: 'notObject' }] });
  });

  it('refuses an empty activities array', () => {
    expect(validateWorkflowJson('{"activities":[]}')).toEqual({
      ok: false,
      issues: [{ code: 'noActivities' }],
    });
  });

  it('refuses an activity type outside the pinned vocabulary and names it', () => {
    const result = validateWorkflowJson(
      JSON.stringify({ activities: [{ type: 'Sequence' }, { type: 'Script' }] }),
    );

    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.issues).toEqual([{ code: 'unknownType', index: 2, value: 'Script' }]);
    }
  });

  it('refuses an activity without a type', () => {
    const result = validateWorkflowJson(JSON.stringify({ activities: [{}] }));

    expect(result.ok).toBe(false);
    if (!result.ok) expect(result.issues[0]).toEqual({ code: 'missingType', index: 1 });
  });

  it('refuses a repeated activity id', () => {
    const result = validateWorkflowJson(
      JSON.stringify({
        activities: [
          { id: 'start', type: 'Sequence' },
          { id: 'start', type: 'WriteLine' },
        ],
      }),
    );

    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.issues).toEqual([{ code: 'duplicateId', index: 2, value: 'start' }]);
    }
  });

  it('refuses more than the host allows in one body', () => {
    const activities = Array.from({ length: MAX_WORKFLOW_ACTIVITIES + 1 }, (_value, index) => ({
      id: `a-${index}`,
      type: 'Sequence',
    }));

    expect(validateWorkflowJson(JSON.stringify({ activities }))).toEqual({
      ok: false,
      issues: [{ code: 'tooManyActivities' }],
    });
  });
});
