using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed class ApplicantDraftReminderOptions
{
    public const string SectionName = "ApplicantDraftReminders";

    public bool Enabled { get; set; } = true;

    public int IntervalMinutes { get; set; } = 60;

    public int ReminderAfterHours { get; set; } = 24;

    public int ReminderIntervalHours { get; set; } = 24;

    public int MaxReminders { get; set; } = 3;

    public string ResumeBaseUrl { get; set; } = "https://portal.optimafy.local/applications";
}

public sealed record ApplicantDraftReminderResult(int Sent, IReadOnlyList<string> DraftNumbers);

/// <summary>
/// The reminder sweep: drafts untouched for the configured window get one reminder email per interval,
/// up to a maximum, each carrying a deep link that resumes the draft. A save resets the reminder window.
/// </summary>
public sealed class ApplicantDraftReminderJob
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantNotifications _notifications;
    private readonly ApplicantActivities _activities;
    private readonly ISystemClock _clock;
    private readonly ApplicantDraftReminderOptions _options;

    public ApplicantDraftReminderJob(
        OptimumCoreDbContext db,
        ApplicantNotifications notifications,
        ApplicantActivities activities,
        ISystemClock clock,
        IOptions<ApplicantDraftReminderOptions> options)
    {
        _db = db;
        _notifications = notifications;
        _activities = activities;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<ApplicantDraftReminderResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new ApplicantDraftReminderResult(0, []);
        }

        var now = _clock.UtcNow;
        var staleBefore = now.AddHours(-Math.Max(1, _options.ReminderAfterHours));
        var intervalBefore = now.AddHours(-Math.Max(1, _options.ReminderIntervalHours));

        var drafts = await _db.ApplicantDrafts
            .Where(draft => draft.Status == ApplicantDraftStatus.Draft
                            && draft.UpdatedAt <= staleBefore
                            && draft.ReminderCount < _options.MaxReminders
                            && (draft.LastReminderAt == null || draft.LastReminderAt <= intervalBefore))
            .OrderBy(draft => draft.UpdatedAt)
            .Take(100)
            .ToArrayAsync(cancellationToken);

        var sent = new List<string>();

        foreach (var draft in drafts)
        {
            var applicant = await _db.Applicants.FirstOrDefaultAsync(
                row => row.Id == draft.ApplicantId, cancellationToken);

            if (applicant is null || !applicant.IsActive)
            {
                continue;
            }

            var resumeUrl = $"{_options.ResumeBaseUrl.TrimEnd('/')}/{draft.DraftNumber}";

            _notifications.DraftReminder(applicant, draft.DraftNumber, draft.PackageCode, resumeUrl);
            draft.MarkReminder(now);

            await _activities.AppendAsync(
                applicant.Id,
                ApplicantActivityActions.DraftReminderSent,
                nameof(ApplicantDraft),
                draft.Id.ToString("D"),
                draft.DraftNumber,
                null,
                $"Draft reminder {draft.ReminderCount} sent for {draft.DraftNumber}.",
                cancellationToken: cancellationToken);

            sent.Add(draft.DraftNumber);
        }

        if (sent.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new ApplicantDraftReminderResult(sent.Count, sent);
    }
}

/// <summary>Runs <see cref="ApplicantDraftReminderJob"/> on the configured interval.</summary>
public sealed class ApplicantDraftReminderHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ApplicantDraftReminderOptions _options;
    private readonly ILogger<ApplicantDraftReminderHostedService> _logger;

    public ApplicantDraftReminderHostedService(
        IServiceScopeFactory scopes,
        IOptions<ApplicantDraftReminderOptions> options,
        ILogger<ApplicantDraftReminderHostedService> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes)));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                await using var scope = _scopes.CreateAsyncScope();
                var job = scope.ServiceProvider.GetRequiredService<ApplicantDraftReminderJob>();
                var result = await job.RunAsync(stoppingToken);

                if (result.Sent > 0)
                {
                    _logger.LogInformation("Sent {Count} draft reminders", result.Sent);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Draft reminder sweep failed; retrying on the next tick");
            }
        }
    }
}
