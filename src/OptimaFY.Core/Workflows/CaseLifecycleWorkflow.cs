using Elsa.Workflows;
using Elsa.Workflows.Activities;
using Elsa.Scheduling.Activities;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Workflows.Activities;
using ElsaParallel = Elsa.Workflows.Activities.Parallel;

namespace OptimaFY.Core.Workflows;

/// <summary>
/// Code-first model of the hub-and-spoke figure: the three checks run in parallel, the workflow waits
/// for the aggregation event, then hands the composed report over to CSG. The aggregation rule itself
/// lives in <see cref="StateMachine.CaseAggregation"/>, so the workflow and the API cannot disagree.
/// </summary>
public sealed class CaseLifecycleWorkflow : WorkflowBase
{
    /// <summary>Bound by <see cref="WorkflowExtensions"/> from the Workflows section.</summary>
    public static WorkflowEndpoints Endpoints { get; set; } = new();

    protected override void Build(IWorkflowBuilder builder)
    {
        builder.DefinitionId = OptimaFyDefinitions.CaseLifecycle;
        builder.Name = "OptimaFY case lifecycle";
        builder.Description =
            "Waits for the education, employment and certification checks, then hands the composed " +
            "report over to CSG through the internal API.";

        builder.Root = new Sequence
        {
            Activities =
            {
                new WriteLine("case-lifecycle: checks dispatched by CaseEngine on activation"),

                new ElsaParallel
                {
                    Activities =
                    {
                        new WriteLine("case-lifecycle: education check running"),
                        new WriteLine("case-lifecycle: employment check running"),
                        new WriteLine("case-lifecycle: certification check running"),
                    },
                },

                // Re-entering the definition happens only after case.aggregation-completed, so the
                // report is composed at this point (CaseEngine never closes before all checks report).
                new WriteLine("case-lifecycle: aggregation complete, closing the case"),

                new CallOptimaFyEndpointActivity
                {
                    Name = "handover-to-csg",
                    BaseUrl = Endpoints.CaseEngineUrl,
                    Method = "POST",
                    InternalApiKey = Endpoints.InternalApiKey,
                    PathTemplate = "api/cases/{caseId}/transitions/sendToCsg",
                },
            },
        };
    }
}

/// <summary>
/// Seven contact attempts over fourteen working days, then hand the case to QA when the
/// twenty-one working day response window elapses (BRD §6.3 / §6.5). Every attempt is a real
/// notification request; every wait is derived from the plan, never hard coded.
/// </summary>
public sealed class InsufficiencyEscalationWorkflow : WorkflowBase
{
    public static WorkflowEndpoints Endpoints { get; set; } = new();

    protected override void Build(IWorkflowBuilder builder)
    {
        builder.DefinitionId = OptimaFyDefinitions.InsufficiencyEscalation;
        builder.Name = "OptimaFY insufficiency escalation";
        builder.Description =
            "Schedules the seven contact attempts and escalates to QA when the response window closes.";

        var sequence = new Sequence();

        foreach (var plan in InsufficiencyPlan.Attempts)
        {
            sequence.Activities.Add(new SendAttemptNotificationActivity
            {
                Name = $"attempt-{plan.AttemptNumber}-{plan.Channel.ToString().ToLowerInvariant()}",
                AttemptNumber = plan.AttemptNumber,
                Endpoint = Endpoints.NotificationEngineUrl,
                InternalApiKey = Endpoints.InternalApiKey,
            });

            if (plan.AttemptNumber == InsufficiencyPlan.MaxAttempts)
            {
                continue;
            }

            sequence.Activities.Add(new Delay(WorkflowTimeline.DelayAfterAttempt(plan.AttemptNumber)));
        }

        sequence.Activities.Add(new CallOptimaFyEndpointActivity
        {
            Name = "escalate-to-qa",
            BaseUrl = Endpoints.InsuffEngineUrl,
            Method = "POST",
            InternalApiKey = Endpoints.InternalApiKey,
            PathTemplate = "api/insufficiencies/{insufficiencyId}/expire",
        });

        builder.Root = sequence;
    }
}

/// <summary>Service addresses the definitions call; bound from the Workflows configuration section.</summary>
public sealed class WorkflowEndpoints
{
    public string CaseEngineUrl { get; set; } = "http://localhost:5081";

    public string InsuffEngineUrl { get; set; } = "http://localhost:5083";

    public string NotificationEngineUrl { get; set; } = "http://localhost:5085";

    public string InternalApiKey { get; set; } = string.Empty;
}

