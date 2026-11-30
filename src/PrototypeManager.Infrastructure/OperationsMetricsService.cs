using Microsoft.EntityFrameworkCore;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class OperationsMetricsService(PrototypeManagerDbContext dbContext) : IOperationsMetricsService
{
    public async Task<OperationsMetricsReport> GetReportAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var last7Days = now.AddDays(-7);
        var last30Days = now.AddDays(-30);

        var prototypes = await dbContext.Prototypes.AsNoTracking()
            .Where(prototype => prototype.Status != PrototypeStatus.Deleted)
            .Select(prototype => new PrototypeTiming(prototype.Id, prototype.Name, prototype.CreatedAt))
            .ToListAsync(cancellationToken);

        var prototypeLookup = prototypes.ToDictionary(prototype => prototype.Id);

        // Order in memory: SQLite cannot ORDER BY DateTimeOffset in SQL.
        var setupCompletedEvents = (await dbContext.AuditEvents.AsNoTracking()
            .Where(audit => audit.Action == ProvisioningTasks.SetupCompletedAction && audit.PrototypeId != null)
            .ToListAsync(cancellationToken))
            .OrderByDescending(audit => audit.CreatedAt)
            .ToList();

        var siteVerifyEvents = await dbContext.AuditEvents.AsNoTracking()
            .Where(audit =>
                audit.Action == ProvisioningTasks.CompletedAction &&
                audit.Details == ProvisioningTasks.SiteVerify &&
                audit.PrototypeId != null)
            .ToListAsync(cancellationToken);

        var createJobs = await dbContext.ProvisioningJobs.AsNoTracking()
            .Where(job =>
                (job.Type == ProvisioningJobType.Create || job.Type == ProvisioningJobType.Retry) &&
                job.Status == ProvisioningJobStatus.Succeeded &&
                job.CompletedAt != null)
            .ToListAsync(cancellationToken);

        var createSamples = BuildCreateSamples(
            prototypeLookup,
            setupCompletedEvents,
            siteVerifyEvents,
            createJobs);

        var changeJobs = await dbContext.ProvisioningJobs.AsNoTracking()
            .Where(job =>
                (job.Type == ProvisioningJobType.UpdatePassword ||
                 job.Type == ProvisioningJobType.UpdateAppSettings ||
                 job.Type == ProvisioningJobType.Delete) &&
                job.Status == ProvisioningJobStatus.Succeeded &&
                job.StartedAt != null &&
                job.CompletedAt != null)
            .ToListAsync(cancellationToken);

        var changeDurations = changeJobs
            .Select(job => job.CompletedAt!.Value - job.StartedAt!.Value)
            .Where(duration => duration >= TimeSpan.Zero)
            .ToList();

        var changeByType = changeJobs
            .GroupBy(job => job.Type)
            .Select(group => new JobTypeDurationSummary
            {
                JobType = FormatJobType(group.Key),
                Duration = Summarise(group
                    .Select(job => job.CompletedAt!.Value - job.StartedAt!.Value)
                    .Where(duration => duration >= TimeSpan.Zero)
                    .ToList())
            })
            .OrderBy(summary => summary.JobType)
            .ToList();

        // Filter CreatedAt in memory: SQLite cannot translate DateTimeOffset comparisons in SQL.
        var userChanges = (await dbContext.AuditEvents.AsNoTracking()
            .Where(audit => audit.ActorEmail != "system")
            .Select(audit => new { audit.ActorEmail, audit.CreatedAt })
            .ToListAsync(cancellationToken))
            .Where(audit =>
                !string.IsNullOrWhiteSpace(audit.ActorEmail) &&
                audit.CreatedAt >= last30Days)
            .ToList();

        var users = await dbContext.AppUsers.AsNoTracking()
            .Select(user => new { user.Email, user.LastSignedInAt })
            .ToListAsync(cancellationToken);

        var usersByEmail = users
            .GroupBy(user => user.Email, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().LastSignedInAt, StringComparer.OrdinalIgnoreCase);

        var topUsers = userChanges
            .GroupBy(change => change.ActorEmail, StringComparer.OrdinalIgnoreCase)
            .Select(group => new UserActivityRow
            {
                Email = group.Key,
                ChangeCountLast30Days = group.Count(),
                LastChangeAt = group.Max(change => change.CreatedAt),
                LastSignedInAt = usersByEmail.GetValueOrDefault(group.Key)
            })
            .OrderByDescending(row => row.ChangeCountLast30Days)
            .ThenBy(row => row.Email, StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        return new OperationsMetricsReport
        {
            GeneratedAt = now,
            CreateDuration = Summarise(createSamples.Select(sample => sample.Duration).ToList()),
            ChangeProcessingDuration = Summarise(changeDurations),
            ChangeDurationsByType = changeByType,
            RecentCreates = createSamples
                .OrderByDescending(sample => sample.CompletedAt)
                .Take(20)
                .ToList(),
            ActiveUsersLast7Days = users.Count(user => user.LastSignedInAt >= last7Days),
            ActiveUsersLast30Days = users.Count(user => user.LastSignedInAt >= last30Days),
            UsersMakingChangesLast7Days = userChanges
                .Where(change => change.CreatedAt >= last7Days)
                .Select(change => change.ActorEmail)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            UsersMakingChangesLast30Days = userChanges
                .Select(change => change.ActorEmail)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            TopUsersMakingChanges = topUsers
        };
    }

    private static List<CreateDurationSample> BuildCreateSamples(
        IReadOnlyDictionary<Guid, PrototypeTiming> prototypes,
        IReadOnlyList<AuditEvent> setupCompletedEvents,
        IReadOnlyList<AuditEvent> siteVerifyEvents,
        IReadOnlyList<ProvisioningJob> createJobs)
    {
        var samples = new Dictionary<Guid, CreateDurationSample>();

        foreach (var audit in setupCompletedEvents)
        {
            if (audit.PrototypeId is not Guid prototypeId ||
                !prototypes.TryGetValue(prototypeId, out var prototype))
            {
                continue;
            }

            var duration = TryParseDurationSeconds(audit.Details)
                ?? (audit.CreatedAt - prototype.CreatedAt);

            if (duration < TimeSpan.Zero)
            {
                continue;
            }

            samples[prototypeId] = new CreateDurationSample
            {
                PrototypeId = prototypeId,
                PrototypeName = prototype.Name,
                StartedAt = prototype.CreatedAt,
                CompletedAt = audit.CreatedAt,
                Duration = duration
            };
        }

        foreach (var group in siteVerifyEvents.GroupBy(audit => audit.PrototypeId!.Value))
        {
            if (samples.ContainsKey(group.Key) || !prototypes.TryGetValue(group.Key, out var prototype))
            {
                continue;
            }

            var completedAt = group.Min(audit => audit.CreatedAt);
            var duration = completedAt - prototype.CreatedAt;
            if (duration < TimeSpan.Zero)
            {
                continue;
            }

            samples[group.Key] = new CreateDurationSample
            {
                PrototypeId = group.Key,
                PrototypeName = prototype.Name,
                StartedAt = prototype.CreatedAt,
                CompletedAt = completedAt,
                Duration = duration
            };
        }

        foreach (var group in createJobs.GroupBy(job => job.PrototypeId))
        {
            if (samples.ContainsKey(group.Key) || !prototypes.TryGetValue(group.Key, out var prototype))
            {
                continue;
            }

            var completedAt = group.Min(job => job.CompletedAt!.Value);
            var duration = completedAt - prototype.CreatedAt;
            if (duration < TimeSpan.Zero)
            {
                continue;
            }

            samples[group.Key] = new CreateDurationSample
            {
                PrototypeId = group.Key,
                PrototypeName = prototype.Name,
                StartedAt = prototype.CreatedAt,
                CompletedAt = completedAt,
                Duration = duration
            };
        }

        return samples.Values.ToList();
    }

    private sealed record PrototypeTiming(Guid Id, string Name, DateTimeOffset CreatedAt);

    private static TimeSpan? TryParseDurationSeconds(string details)
    {
        const string prefix = "durationSeconds=";
        if (string.IsNullOrWhiteSpace(details) ||
            !details.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(details[prefix.Length..], out var seconds) ||
            seconds < 0)
        {
            return null;
        }

        return TimeSpan.FromSeconds(seconds);
    }

    private static DurationSummary Summarise(IReadOnlyList<TimeSpan> durations)
    {
        if (durations.Count == 0)
        {
            return new DurationSummary();
        }

        var ordered = durations.OrderBy(duration => duration).ToList();
        var averageTicks = ordered.Average(duration => duration.Ticks);

        return new DurationSummary
        {
            SampleCount = ordered.Count,
            Average = TimeSpan.FromTicks(Convert.ToInt64(averageTicks)),
            Median = Percentile(ordered, 0.5),
            P95 = Percentile(ordered, 0.95),
            Min = ordered[0],
            Max = ordered[^1]
        };
    }

    private static TimeSpan Percentile(IReadOnlyList<TimeSpan> ordered, double percentile)
    {
        if (ordered.Count == 1)
        {
            return ordered[0];
        }

        var index = (int)Math.Ceiling(percentile * ordered.Count) - 1;
        index = Math.Clamp(index, 0, ordered.Count - 1);
        return ordered[index];
    }

    private static string FormatJobType(ProvisioningJobType type) => type switch
    {
        ProvisioningJobType.UpdatePassword => "Update password",
        ProvisioningJobType.UpdateAppSettings => "Sync config vars",
        ProvisioningJobType.Delete => "Delete hosting",
        _ => type.ToString()
    };
}
