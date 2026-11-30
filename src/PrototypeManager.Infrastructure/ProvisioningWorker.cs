using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Azure.Identity;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class ProvisioningWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<GitHubOptions> githubOptions,
    ILogger<ProvisioningWorker> logger) : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TemporarySkuInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SetupJobTimeout = TimeSpan.FromMinutes(25);
    private static readonly TimeSpan StaleRunningJobAge = TimeSpan.FromMinutes(30);

    private readonly GitHubOptions _githubOptions = githubOptions.Value;
    private DateTimeOffset _nextTemporarySkuCheck = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processedJob = false;

            try
            {
                processedJob = await ProcessNextJobAsync(stoppingToken);

                if (DateTimeOffset.UtcNow >= _nextTemporarySkuCheck)
                {
                    await ProcessExpiredTemporarySkusAsync(stoppingToken);
                    _nextTemporarySkuCheck = DateTimeOffset.UtcNow.Add(TemporarySkuInterval);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Provisioning worker encountered an unexpected error.");
            }

            // Poll quickly when work was found; otherwise ease off to spare Basic SQL DTUs.
            await Task.Delay(processedJob ? TimeSpan.FromSeconds(2) : IdleDelay, stoppingToken);
        }
    }

    private async Task ProcessExpiredTemporarySkusAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var prototypeService = scope.ServiceProvider.GetRequiredService<IPrototypeService>();

        try
        {
            await prototypeService.ProcessExpiredTemporarySkusAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Failed while reverting expired temporary App Service plans.");
        }
    }

    private async Task<bool> ProcessNextJobAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PrototypeManagerDbContext>();
        var provisioner = scope.ServiceProvider.GetRequiredService<IPrototypeProvisioner>();
        var githubDeploymentService = scope.ServiceProvider.GetRequiredService<IGitHubDeploymentService>();
        var auditService = scope.ServiceProvider.GetRequiredService<IAuditService>();
        var secretStore = scope.ServiceProvider.GetRequiredService<IJobSecretStore>();
        var rollbackService = scope.ServiceProvider.GetRequiredService<ProvisioningRollbackService>();
        var appSettingsService = scope.ServiceProvider.GetRequiredService<IPrototypeAppSettingsService>();
        var githubRepositoryScaffoldService = scope.ServiceProvider.GetRequiredService<IGitHubRepositoryScaffoldService>();
        var prototypeReadyNotifier = scope.ServiceProvider.GetRequiredService<IPrototypeReadyNotifier>();

        await ReclaimStaleRunningJobsAsync(dbContext, auditService, cancellationToken);

        var hasQueuedJobs = await dbContext.ProvisioningJobs
            .AsNoTracking()
            .AnyAsync(x => x.Status == ProvisioningJobStatus.Queued, cancellationToken);

        if (!hasQueuedJobs)
        {
            return false;
        }

        var queuedJobs = await dbContext.ProvisioningJobs
            .Include(x => x.Prototype)
            .Where(x => x.Status == ProvisioningJobStatus.Queued)
            .ToListAsync(cancellationToken);

        var job = SelectNextJob(queuedJobs);

        if (job?.Prototype is null)
        {
            return false;
        }

        job.Status = ProvisioningJobStatus.Running;
        job.StartedAt = DateTimeOffset.UtcNow;
        job.AttemptCount = Math.Max(job.AttemptCount, 0) + 1;

        if (job.Type is ProvisioningJobType.Create or ProvisioningJobType.Retry)
        {
            job.Prototype.Status = PrototypeStatus.Provisioning;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var prototype = job.Prototype;
        await ProvisioningActivityRecorder.RecordStepAsync(
            auditService,
            logger,
            job.PrototypeId,
            prototype.Slug,
            $"Running {job.Type} job (attempt {job.AttemptCount}).");

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (IsSetupJob(job.Type))
            {
                timeoutCts.CancelAfter(SetupJobTimeout);
            }

            string? successDetails;
            try
            {
                successDetails = await ExecuteJobAsync(
                    job,
                    provisioner,
                    githubDeploymentService,
                    githubRepositoryScaffoldService,
                    appSettingsService,
                    secretStore,
                    dbContext,
                    timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && IsSetupJob(job.Type))
            {
                throw new TimeoutException(
                    $"Setup job {job.Type} timed out after {(int)SetupJobTimeout.TotalMinutes} minutes. Cancel setup to clean up, or retry.");
            }

            // User may have abandoned setup while this job was still running.
            await dbContext.Entry(job).ReloadAsync(cancellationToken);
            if (job.Status == ProvisioningJobStatus.Cancelled)
            {
                logger.LogWarning(
                    "Provisioning job {JobId} ({JobType}) finished work but was cancelled; discarding success and leaving cleanup to Delete.",
                    job.Id,
                    job.Type);

                if (job.Type is ProvisioningJobType.Create or ProvisioningJobType.Retry)
                {
                    // Create may have marked the prototype Live in memory — undo that.
                    if (prototype.Status == PrototypeStatus.Live)
                    {
                        prototype.Status = PrototypeStatus.Deleting;
                    }
                }

                await dbContext.SaveChangesAsync(cancellationToken);
                await auditService.RecordAsync(
                    job.PrototypeId,
                    "system",
                    $"{job.Type} cancelled",
                    "Job work completed after the user abandoned setup; success was discarded.");
                return true;
            }

            job.Status = ProvisioningJobStatus.Succeeded;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.ErrorMessage = null;

            await dbContext.SaveChangesAsync(cancellationToken);

            if (job.Type is ProvisioningJobType.Create or ProvisioningJobType.Retry)
            {
                await ProvisioningTaskRecorder.RecordCompletedAsync(
                    auditService,
                    logger,
                    prototype.Id,
                    prototype.Slug,
                    ProvisioningTasks.AzureResources);

                await NotifyPrototypeReadyAsync(
                    prototypeReadyNotifier,
                    secretStore,
                    job,
                    prototype,
                    cancellationToken);

                var queuedGitHubDeployment = await QueueGitHubDeploymentIfNeededAsync(
                    dbContext,
                    auditService,
                    prototype,
                    cancellationToken);

                if (!queuedGitHubDeployment)
                {
                    await RecordSetupCompletedIfNeededAsync(
                        dbContext,
                        auditService,
                        prototype,
                        job.CompletedAt!.Value,
                        cancellationToken);
                }
            }
            else if (job.Type == ProvisioningJobType.ScaffoldGitHubRepository)
            {
                await QueueHostingAfterScaffoldAsync(dbContext, secretStore, job, cancellationToken);

                if (prototype.Status == PrototypeStatus.Live)
                {
                    await QueueGitHubDeploymentIfNeededAsync(dbContext, auditService, prototype, cancellationToken);
                }
            }
            else if (job.Type is ProvisioningJobType.ConfigureGitHubDeployment)
            {
                await RemovePrototypeSecretsAsync(dbContext, secretStore, prototype.Id, cancellationToken);
                await RecordSetupCompletedIfNeededAsync(
                    dbContext,
                    auditService,
                    prototype,
                    job.CompletedAt!.Value,
                    cancellationToken);
            }
            else if (job.Type == ProvisioningJobType.UpdatePassword &&
                     !string.IsNullOrWhiteSpace(job.SecretReference))
            {
                await secretStore.RemoveAsync(job.SecretReference);
            }

            await auditService.RecordAsync(
                job.PrototypeId,
                "system",
                $"{job.Type} succeeded",
                successDetails ?? $"Provisioning job {job.Type} completed successfully.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Provisioning job {JobId} failed.", job.Id);

            job.Status = ProvisioningJobStatus.Failed;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.ErrorMessage = GetUserFacingErrorMessage(exception);

            if (ShouldRollbackSetup(job.Type))
            {
                await ProvisioningRollbackService.CancelQueuedJobsAsync(dbContext, prototype.Id, cancellationToken);
                await rollbackService.RollbackSetupAsync(
                    prototype,
                    provisioner,
                    job,
                    job.ErrorMessage,
                    cancellationToken);
            }
            else if (job.Type is ProvisioningJobType.Delete)
            {
                var deletionPolicy = scope.ServiceProvider.GetRequiredService<IPrototypeAzureDeletionPolicy>();
                prototype.Status = await deletionPolicy.ShouldDeleteAzureResourcesAsync(prototype, cancellationToken)
                    ? PrototypeStatus.Live
                    : PrototypeStatus.Failed;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await auditService.RecordAsync(job.PrototypeId, "system", $"{job.Type} failed", job.ErrorMessage);
        }

        return true;
    }

    private static string GetUserFacingErrorMessage(Exception exception) =>
        exception switch
        {
            CredentialUnavailableException =>
                "Azure sign-in has expired. Run az login, then try again.",
            _ when exception.Message.Contains("DefaultAzureCredential failed", StringComparison.Ordinal) =>
                "Azure sign-in has expired. Run az login, then try again.",
            _ when exception.Message.Contains("MaxNumberOfServerFarmsInSkuPerSubscription", StringComparison.Ordinal) ||
                   exception.Message.Contains("maximum number of Free ServerFarms", StringComparison.OrdinalIgnoreCase) =>
                "This Azure subscription already has 10 Free (F1) App Service plans — the maximum Azure allows. " +
                "Prototype Manager shares Free plans across apps; delete unused prototypes (or unused Free plans outside the pool) in Azure, then retry.",
            _ => exception.Message
        };

    // Only tear down Azure when hosting itself failed. Keep existing azurewebsites resources
    // if GitHub configure/deploy fails so the prototype can be retried without recreate.
    private static bool ShouldRollbackSetup(ProvisioningJobType jobType) =>
        jobType is ProvisioningJobType.Create
            or ProvisioningJobType.Retry
            or ProvisioningJobType.ScaffoldGitHubRepository;

    private static bool IsSetupJob(ProvisioningJobType jobType) =>
        jobType is ProvisioningJobType.Create
            or ProvisioningJobType.Retry
            or ProvisioningJobType.ScaffoldGitHubRepository
            or ProvisioningJobType.ConfigureGitHubDeployment;

    private static async Task ReclaimStaleRunningJobsAsync(
        PrototypeManagerDbContext dbContext,
        IAuditService auditService,
        CancellationToken cancellationToken)
    {
        var staleBefore = DateTimeOffset.UtcNow.Subtract(StaleRunningJobAge);
        // Filter StartedAt in memory: SQLite + string-converted enums cannot translate
        // nullable DateTimeOffset comparisons together with Status in one expression.
        var runningJobs = await dbContext.ProvisioningJobs
            .Where(job => job.Status == ProvisioningJobStatus.Running)
            .ToListAsync(cancellationToken);
        var staleJobs = runningJobs
            .Where(job => job.StartedAt is { } startedAt && startedAt < staleBefore)
            .ToList();

        if (staleJobs.Count == 0)
        {
            return;
        }

        foreach (var staleJob in staleJobs)
        {
            staleJob.Status = ProvisioningJobStatus.Failed;
            staleJob.CompletedAt = DateTimeOffset.UtcNow;
            staleJob.ErrorMessage =
                $"Marked failed because the job stayed Running longer than {(int)StaleRunningJobAge.TotalMinutes} minutes.";
            await auditService.RecordAsync(
                staleJob.PrototypeId,
                "system",
                $"{staleJob.Type} timed out",
                staleJob.ErrorMessage);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static ProvisioningJob? SelectNextJob(IReadOnlyList<ProvisioningJob> queuedJobs)
    {
        // Prefer Delete jobs so abandoned setups can tidy up even while other work is queued.
        var deleteJob = queuedJobs
            .Where(job => job.Type == ProvisioningJobType.Delete)
            .OrderBy(job => job.CreatedAt)
            .FirstOrDefault();
        if (deleteJob is not null)
        {
            return deleteJob;
        }

        var runnableJobs = queuedJobs
            .Where(job =>
                job.Prototype?.Status is not (PrototypeStatus.Deleting or PrototypeStatus.Deleted) &&
                !IsBlockedByPendingScaffold(job, queuedJobs))
            .OrderBy(job => job.CreatedAt)
            .ToList();

        return runnableJobs.FirstOrDefault();
    }

    private static bool IsBlockedByPendingScaffold(ProvisioningJob job, IReadOnlyList<ProvisioningJob> queuedJobs)
    {
        if (job.Type is not (ProvisioningJobType.Create or ProvisioningJobType.Retry))
        {
            return false;
        }

        if (job.Prototype?.RequiresRepositoryScaffold != true)
        {
            return false;
        }

        return queuedJobs.Any(otherJob =>
            otherJob.PrototypeId == job.PrototypeId &&
            otherJob.Type == ProvisioningJobType.ScaffoldGitHubRepository);
    }

    private static async Task QueueHostingAfterScaffoldAsync(
        PrototypeManagerDbContext dbContext,
        IJobSecretStore secretStore,
        ProvisioningJob scaffoldJob,
        CancellationToken cancellationToken)
    {
        var hostingAlreadyQueued = await dbContext.ProvisioningJobs.AnyAsync(
            job => job.PrototypeId == scaffoldJob.PrototypeId &&
                   (job.Type == ProvisioningJobType.Create || job.Type == ProvisioningJobType.Retry) &&
                   (job.Status == ProvisioningJobStatus.Queued ||
                    job.Status == ProvisioningJobStatus.Running ||
                    job.Status == ProvisioningJobStatus.Succeeded),
            cancellationToken);

        if (hostingAlreadyQueued)
        {
            return;
        }

        await RequireSecretAsync(secretStore, dbContext, scaffoldJob.SecretReference);

        dbContext.ProvisioningJobs.Add(new ProvisioningJob
        {
            PrototypeId = scaffoldJob.PrototypeId,
            Type = ProvisioningJobType.Create,
            Status = ProvisioningJobStatus.Queued,
            CreatedAt = DateTimeOffset.UtcNow,
            AttemptCount = 0,
            SecretReference = scaffoldJob.SecretReference
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<bool> QueueGitHubDeploymentIfNeededAsync(
        PrototypeManagerDbContext dbContext,
        IAuditService auditService,
        Prototype prototype,
        CancellationToken cancellationToken)
    {
        if (!_githubOptions.AutoConfigureDeployment || prototype.Status != PrototypeStatus.Live)
        {
            return false;
        }

        var alreadyConfigured = await dbContext.ProvisioningJobs.AnyAsync(
            x => x.PrototypeId == prototype.Id &&
                 x.Type == ProvisioningJobType.ConfigureGitHubDeployment &&
                 (x.Status == ProvisioningJobStatus.Queued ||
                  x.Status == ProvisioningJobStatus.Running ||
                  x.Status == ProvisioningJobStatus.Succeeded),
            cancellationToken);

        if (alreadyConfigured)
        {
            return false;
        }

        dbContext.ProvisioningJobs.Add(new ProvisioningJob
        {
            PrototypeId = prototype.Id,
            Type = ProvisioningJobType.ConfigureGitHubDeployment,
            Status = ProvisioningJobStatus.Queued,
            CreatedAt = DateTimeOffset.UtcNow,
            AttemptCount = 0
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        await ProvisioningActivityRecorder.RecordStepAsync(
            auditService,
            logger,
            prototype.Id,
            prototype.Slug,
            "Queued GitHub deployment configuration.");

        return true;
    }

    private static async Task RecordSetupCompletedIfNeededAsync(
        PrototypeManagerDbContext dbContext,
        IAuditService auditService,
        Prototype prototype,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken)
    {
        var alreadyRecorded = await dbContext.AuditEvents.AsNoTracking().AnyAsync(
            audit =>
                audit.PrototypeId == prototype.Id &&
                audit.Action == ProvisioningTasks.SetupCompletedAction,
            cancellationToken);

        if (alreadyRecorded)
        {
            return;
        }

        var durationSeconds = Math.Max(0, (int)(completedAt - prototype.CreatedAt).TotalSeconds);
        await auditService.RecordAsync(
            prototype.Id,
            "system",
            ProvisioningTasks.SetupCompletedAction,
            $"durationSeconds={durationSeconds}");
    }

    private static async Task<string?> ExecuteJobAsync(
        ProvisioningJob job,
        IPrototypeProvisioner provisioner,
        IGitHubDeploymentService githubDeploymentService,
        IGitHubRepositoryScaffoldService githubRepositoryScaffoldService,
        IPrototypeAppSettingsService appSettingsService,
        IJobSecretStore secretStore,
        PrototypeManagerDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var prototype = job.Prototype ?? throw new InvalidOperationException("Provisioning job prototype was not loaded.");

        switch (job.Type)
        {
            case ProvisioningJobType.ScaffoldGitHubRepository:
            {
                await githubRepositoryScaffoldService.ScaffoldAsync(prototype, cancellationToken);
                return "GitHub repository created and GOV.UK Prototype Kit code added.";
            }
            case ProvisioningJobType.Create:
            case ProvisioningJobType.Retry:
            {
                var secret = await RequireSecretAsync(secretStore, dbContext, job.SecretReference);
                var result = await provisioner.CreatePrototypeAsync(prototype, secret, cancellationToken);
                ApplyProvisioningResult(prototype, result);
                prototype.Status = PrototypeStatus.Live;
                return null;
            }
            case ProvisioningJobType.UpdatePassword:
            {
                var secret = await RequireSecretAsync(secretStore, dbContext, job.SecretReference);
                await provisioner.UpdatePasswordAsync(prototype, secret, cancellationToken);
                return null;
            }
            case ProvisioningJobType.ConfigureGitHubDeployment:
            {
                var result = await githubDeploymentService.ConfigureAsync(prototype, cancellationToken);
                return result.Message;
            }
            case ProvisioningJobType.Delete:
            {
                // Safety: never auto-delete GitHub repositories. Azure hosting is removed,
                // the manager entry is marked deleted, and scaffolded repos stay in GitHub
                // for manual cleanup via Admin → GitHub cleanup.
                await provisioner.DeletePrototypeAsync(
                    prototype,
                    cancellationToken,
                    forceAzureCleanup: job.ForceAzureCleanup);
                await RemovePrototypeSecretsAsync(dbContext, secretStore, prototype.Id, cancellationToken);
                prototype.Status = PrototypeStatus.Deleted;
                prototype.AzureResourceGroupName = string.Empty;
                prototype.AzureAppServicePlanName = string.Empty;
                prototype.AzureWebAppName = string.Empty;
                prototype.PrototypeUrl = string.Empty;
                prototype.GitHubRepositoryUrl = string.Empty;
                return prototype.RequiresRepositoryScaffold
                    ? "Prototype deleted from Prototype Manager. GitHub repository was left in place for manual cleanup."
                    : null;
            }
            case ProvisioningJobType.UpdateAppSettings:
                await appSettingsService.SyncSettingsAsync(prototype, cancellationToken);
                return "Config vars synced to Azure.";
            default:
                throw new InvalidOperationException($"Unsupported provisioning job type '{job.Type}'.");
        }
    }

    private static void ApplyProvisioningResult(Prototype prototype, ProvisioningResult result)
    {
        prototype.AzureResourceGroupName = result.ResourceGroupName;
        prototype.AzureAppServicePlanName = result.AppServicePlanName;
        prototype.AzureWebAppName = result.WebAppName;
        prototype.PrototypeUrl = result.PrototypeUrl;
    }

    private static async Task NotifyPrototypeReadyAsync(
        IPrototypeReadyNotifier prototypeReadyNotifier,
        IJobSecretStore secretStore,
        ProvisioningJob job,
        Prototype prototype,
        CancellationToken cancellationToken)
    {
        string? password = null;
        if (!string.IsNullOrWhiteSpace(job.SecretReference))
        {
            password = await secretStore.GetAsync(job.SecretReference);
        }

        await prototypeReadyNotifier.NotifyPrototypeReadyAsync(prototype, password, cancellationToken);
    }

    private static async Task RemovePrototypeSecretsAsync(
        PrototypeManagerDbContext dbContext,
        IJobSecretStore secretStore,
        Guid prototypeId,
        CancellationToken cancellationToken)
    {
        var references = await dbContext.ProvisioningJobs
            .Where(job => job.PrototypeId == prototypeId && job.SecretReference != string.Empty)
            .Select(job => job.SecretReference)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var reference in references)
        {
            await secretStore.RemoveAsync(reference);
        }
    }

    private static async Task<string> RequireSecretAsync(
        IJobSecretStore secretStore,
        PrototypeManagerDbContext dbContext,
        string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new InvalidOperationException(
                "The prototype password was not linked to this job. Delete the prototype and create it again.");
        }

        var secret = await secretStore.GetAsync(reference);

        if (string.IsNullOrWhiteSpace(secret))
        {
            secret = await dbContext.ProvisioningJobSecrets
                .AsNoTracking()
                .Where(item => item.Reference == reference)
                .Select(item => item.Secret)
                .SingleOrDefaultAsync();
        }

        return !string.IsNullOrWhiteSpace(secret)
            ? secret
            : throw new InvalidOperationException(
                "The prototype password is no longer available. Delete the prototype and create it again with a new password.");
    }
}
