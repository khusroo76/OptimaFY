using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.InsuffEngine.Domain;

/// <summary>
/// An operator-managed service level agreement for one customer: how many working days the applicant
/// has to respond, where the traffic-light bands sit, and whether the window is suspended while the
/// corrections are reviewed. Insufficiencies snapshot the policy at raise time, so editing a profile
/// only affects cases raised afterwards.
/// </summary>
public sealed class InsufficiencySlaProfile
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Normalized customer key; unique across active profiles.</summary>
    public string CustomerId { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int ResponseWindowWorkingDays { get; private set; }

    public double GreenMaxDays { get; private set; }

    public double AmberMaxDays { get; private set; }

    public double RedMaxDays { get; private set; }

    public double PurpleMaxDays { get; private set; }

    public bool PauseWindowWhileReviewing { get; private set; }

    /// <summary>Channel mix of the seven follow-up attempts ("email,email,call,call,call,sms,whatsapp").</summary>
    public string FollowUpChannelPlan { get; private set; } = InsufficiencyPlan.DefaultChannelPlan;

    public bool IsActive { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public SlaThresholds Thresholds => new(GreenMaxDays, AmberMaxDays, RedMaxDays, PurpleMaxDays);

    public InsufficiencySlaPolicy ToPolicy() => new()
    {
        CustomerId = CustomerId,
        Name = Name,
        ResponseWindowWorkingDays = ResponseWindowWorkingDays,
        Thresholds = Thresholds,
        PauseWindowWhileReviewing = PauseWindowWhileReviewing,
        FollowUpChannels = FollowUpChannelPlan,
    };

    public static InsufficiencySlaProfile Create(
        InsufficiencySlaPolicy policy,
        DateTimeOffset now) =>
        new()
        {
            CustomerId = InsufficiencySlaPolicy.NormalizeCustomerId(policy.CustomerId),
            Name = policy.Name.Trim(),
            ResponseWindowWorkingDays = policy.ResponseWindowWorkingDays,
            GreenMaxDays = policy.Thresholds.GreenMax,
            AmberMaxDays = policy.Thresholds.AmberMax,
            RedMaxDays = policy.Thresholds.RedMax,
            PurpleMaxDays = policy.Thresholds.PurpleMax,
            PauseWindowWhileReviewing = policy.PauseWindowWhileReviewing,
            FollowUpChannelPlan = InsufficiencyPlan.Format(policy.ResolvedFollowUpChannels),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

    public void Update(InsufficiencySlaPolicy policy, DateTimeOffset now)
    {
        Name = policy.Name.Trim();
        ResponseWindowWorkingDays = policy.ResponseWindowWorkingDays;
        GreenMaxDays = policy.Thresholds.GreenMax;
        AmberMaxDays = policy.Thresholds.AmberMax;
        RedMaxDays = policy.Thresholds.RedMax;
        PurpleMaxDays = policy.Thresholds.PurpleMax;
        PauseWindowWhileReviewing = policy.PauseWindowWhileReviewing;
        FollowUpChannelPlan = InsufficiencyPlan.Format(policy.ResolvedFollowUpChannels);
        IsActive = true;
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        UpdatedAt = now;
    }
}
