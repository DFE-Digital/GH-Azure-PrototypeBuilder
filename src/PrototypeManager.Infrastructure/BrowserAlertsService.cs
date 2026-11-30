using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class BrowserAlertsService(
    PrototypeManagerDbContext dbContext,
    IPrototypeService prototypeService) : IBrowserAlertsService
{
    private static readonly TimeSpan AlertWindow = TimeSpan.FromHours(48);

    public async Task<BrowserAlertsTokenStatus> GetTokenStatusAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        var normalised = NormaliseEmail(email);
        if (string.IsNullOrWhiteSpace(normalised))
        {
            return new BrowserAlertsTokenStatus();
        }

        var user = await dbContext.AppUsers.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Email == normalised, cancellationToken);

        return new BrowserAlertsTokenStatus
        {
            HasToken = !string.IsNullOrWhiteSpace(user?.BrowserAlertsTokenHash),
            CreatedAt = user?.BrowserAlertsTokenCreatedAt
        };
    }

    public async Task<string> CreateOrRotateTokenAsync(
        string email,
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        var normalised = NormaliseEmail(email);
        if (string.IsNullOrWhiteSpace(normalised))
        {
            throw new InvalidOperationException("Sign in before creating a browser alerts token.");
        }

        var user = await dbContext.AppUsers.SingleOrDefaultAsync(item => item.Email == normalised, cancellationToken);
        if (user is null)
        {
            user = new AppUser
            {
                Email = normalised,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalised : displayName.Trim(),
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            dbContext.AppUsers.Add(user);
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        user.BrowserAlertsTokenHash = HashToken(token);
        user.BrowserAlertsTokenCreatedAt = DateTimeOffset.UtcNow;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(user.DisplayName))
        {
            user.DisplayName = displayName.Trim();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task RevokeTokenAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalised = NormaliseEmail(email);
        if (string.IsNullOrWhiteSpace(normalised))
        {
            return;
        }

        var user = await dbContext.AppUsers.SingleOrDefaultAsync(item => item.Email == normalised, cancellationToken);
        if (user is null)
        {
            return;
        }

        user.BrowserAlertsTokenHash = null;
        user.BrowserAlertsTokenCreatedAt = null;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<BrowserAlertsFeed?> GetAlertsForTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var hash = HashToken(token.Trim());
        var user = await dbContext.AppUsers.AsNoTracking()
            .SingleOrDefaultAsync(item => item.BrowserAlertsTokenHash == hash, cancellationToken);

        if (user is null)
        {
            return null;
        }

        var prototypes = await prototypeService.GetVisibleAsync(user.Email, user.IsAdmin, isSupport: false);
        var prototypeIds = prototypes.Select(prototype => prototype.Id).ToList();
        if (prototypeIds.Count == 0)
        {
            return new BrowserAlertsFeed { Email = user.Email, Alerts = [] };
        }

        var since = DateTimeOffset.UtcNow - AlertWindow;
        // Filter/sort DateTimeOffset in memory for SQLite compatibility.
        var jobs = (await dbContext.ProvisioningJobs.AsNoTracking()
            .Where(job =>
                prototypeIds.Contains(job.PrototypeId) &&
                job.CompletedAt != null &&
                (job.Status == ProvisioningJobStatus.Succeeded || job.Status == ProvisioningJobStatus.Failed) &&
                (job.Type == ProvisioningJobType.Create ||
                 job.Type == ProvisioningJobType.Retry ||
                 job.Type == ProvisioningJobType.ScaffoldGitHubRepository ||
                 job.Type == ProvisioningJobType.ConfigureGitHubDeployment ||
                 job.Type == ProvisioningJobType.UpdatePassword ||
                 job.Type == ProvisioningJobType.UpdateAppSettings ||
                 job.Type == ProvisioningJobType.Delete))
            .ToListAsync(cancellationToken))
            .Where(job => job.CompletedAt >= since)
            .OrderByDescending(job => job.CompletedAt)
            .ToList();

        var prototypeNames = prototypes.ToDictionary(prototype => prototype.Id, prototype => prototype.Name);
        var alerts = jobs
            .Select(job => ToAlert(job, prototypeNames.GetValueOrDefault(job.PrototypeId, "Prototype")))
            .Take(40)
            .ToList();

        return new BrowserAlertsFeed
        {
            Email = user.Email,
            Alerts = alerts
        };
    }

    private static BrowserAlertItem ToAlert(ProvisioningJob job, string prototypeName)
    {
        var succeeded = job.Status == ProvisioningJobStatus.Succeeded;
        var (kind, title, section) = job.Type switch
        {
            ProvisioningJobType.ConfigureGitHubDeployment when succeeded =>
                ("deployment_succeeded", "Deployment completed", "github-security"),
            ProvisioningJobType.ConfigureGitHubDeployment =>
                ("deployment_failed", "Deployment failed", "github-security"),
            ProvisioningJobType.Create or ProvisioningJobType.Retry when succeeded =>
                ("provisioning_succeeded", "Provisioning completed", "prototype"),
            ProvisioningJobType.Create or ProvisioningJobType.Retry =>
                ("provisioning_failed", "Provisioning failed", "prototype"),
            ProvisioningJobType.ScaffoldGitHubRepository when succeeded =>
                ("repository_ready", "GitHub repository ready", "github-security"),
            ProvisioningJobType.ScaffoldGitHubRepository =>
                ("repository_failed", "GitHub repository setup failed", "github-security"),
            ProvisioningJobType.UpdatePassword when succeeded =>
                ("password_updated", "Password updated", "settings"),
            ProvisioningJobType.UpdatePassword =>
                ("password_failed", "Password update failed", "settings"),
            ProvisioningJobType.UpdateAppSettings when succeeded =>
                ("config_synced", "Config vars synced", "settings"),
            ProvisioningJobType.UpdateAppSettings =>
                ("config_failed", "Config sync failed", "settings"),
            ProvisioningJobType.Delete when succeeded =>
                ("deleted", "Prototype deleted", "prototype"),
            ProvisioningJobType.Delete =>
                ("delete_failed", "Delete failed", "prototype"),
            _ when succeeded =>
                ("job_succeeded", "Job completed", "prototype"),
            _ =>
                ("job_failed", "Job failed", "prototype")
        };

        var detail = string.IsNullOrWhiteSpace(job.ErrorMessage)
            ? $"{JobLabel(job.Type)} finished with status {job.Status}."
            : job.ErrorMessage;

        return new BrowserAlertItem
        {
            Id = job.Id.ToString("N"),
            PrototypeId = job.PrototypeId,
            PrototypeName = prototypeName,
            Kind = kind,
            Title = $"{title}: {prototypeName}",
            Body = detail,
            Path = $"/prototypes/{job.PrototypeId}?section={section}",
            OccurredAt = job.CompletedAt ?? job.CreatedAt
        };
    }

    private static string JobLabel(ProvisioningJobType type) => type switch
    {
        ProvisioningJobType.Create => "Provision hosting",
        ProvisioningJobType.Retry => "Retry provisioning",
        ProvisioningJobType.ConfigureGitHubDeployment => "Configure GitHub deployment",
        ProvisioningJobType.ScaffoldGitHubRepository => "Set up GitHub repository",
        ProvisioningJobType.UpdatePassword => "Update password",
        ProvisioningJobType.UpdateAppSettings => "Sync config vars",
        ProvisioningJobType.Delete => "Delete hosting",
        _ => type.ToString()
    };

    private static string NormaliseEmail(string email) => email.Trim().ToLowerInvariant();

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
