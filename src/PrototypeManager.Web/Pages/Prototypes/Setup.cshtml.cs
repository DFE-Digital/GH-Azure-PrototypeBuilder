using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Web.Pages.Prototypes;

public sealed class SetupModel(
    IPrototypeService prototypeService,
    IProvisioningProgressService provisioningProgressService,
    IOptions<GitHubOptions> githubOptions) : PageModel
{
    private readonly GitHubOptions _githubOptions = githubOptions.Value;

    [TempData]
    public string? StatusMessage { get; set; }

    public Prototype? Prototype { get; private set; }
    public ProvisioningProgressSnapshot Progress { get; private set; } = new();
    public IReadOnlyList<ProvisioningJob> Jobs { get; private set; } = [];
    public IReadOnlyList<PrototypeContact> Contacts { get; private set; } = [];
    public SetupRetryEvaluator.RetryOptions Retry { get; private set; } = new(false, false, false, null, null);

    public bool CanManage =>
        Prototype is not null &&
        PrototypeAccess.CanManagePrototype(
            Prototype,
            Contacts,
            User.GetEmail(),
            User.IsAdmin(),
            User.IsSupport());

    public bool CanDeletePrototype =>
        Prototype is not null &&
        PrototypeAccess.CanDeletePrototype(
            Prototype,
            User.GetEmail(),
            User.IsAdmin(),
            User.IsSupport());

    public bool CanAbandonSetup =>
        CanDeletePrototype &&
        Prototype is not null &&
        Prototype.Status is not (PrototypeStatus.Deleted or PrototypeStatus.Deleting or PrototypeStatus.Archived) &&
        (Progress.IsActive || Progress.IsFailed || !Progress.IsComplete);

    public bool HasLiveHosting =>
        Prototype is not null &&
        (Prototype.Status == PrototypeStatus.Live ||
         (!string.IsNullOrWhiteSpace(Prototype.PrototypeUrl) &&
          Prototype.PrototypeUrl.Contains("azurewebsites.net", StringComparison.OrdinalIgnoreCase)) ||
         !string.IsNullOrWhiteSpace(Prototype.AzureWebAppName));

    public bool ShowStatusMessage =>
        !string.IsNullOrWhiteSpace(StatusMessage) &&
        (Progress.IsComplete || Progress.IsFailed);

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        Prototype = await prototypeService.GetAccessibleAsync(id, User.GetEmail(), User.IsAdmin(), User.IsSupport());

        if (Prototype is null)
        {
            return NotFound();
        }

        Jobs = await prototypeService.GetJobsAsync(id);
        Contacts = await prototypeService.GetContactsAsync(id);
        var auditEvents = await prototypeService.GetAuditEventsAsync(id);

        if (!provisioningProgressService.ShouldShowProgress(Prototype, Jobs, auditEvents))
        {
            return RedirectToPage("/Prototypes/Details", new { id });
        }

        Progress = provisioningProgressService.Build(Prototype, Jobs, auditEvents);
        Retry = SetupRetryEvaluator.Evaluate(
            Prototype,
            Progress,
            Jobs,
            CanManage,
            _githubOptions.IsConfigured);

        return Page();
    }

    public async Task<IActionResult> OnGetProgressAsync(Guid id)
    {
        var prototype = await prototypeService.GetAccessibleAsync(id, User.GetEmail(), User.IsAdmin(), User.IsSupport());

        if (prototype is null)
        {
            return NotFound();
        }

        var jobs = await prototypeService.GetJobsAsync(id);
        var contacts = await prototypeService.GetContactsAsync(id);
        var auditEvents = await prototypeService.GetAuditEventsAsync(id);
        var progress = provisioningProgressService.Build(prototype, jobs, auditEvents);
        var canManage = PrototypeAccess.CanManagePrototype(
            prototype,
            contacts,
            User.GetEmail(),
            User.IsAdmin(),
            User.IsSupport());
        var retry = SetupRetryEvaluator.Evaluate(
            prototype,
            progress,
            jobs,
            canManage,
            _githubOptions.IsConfigured);

        var canDelete = PrototypeAccess.CanDeletePrototype(
            prototype,
            User.GetEmail(),
            User.IsAdmin(),
            User.IsSupport());
        var canAbandon = canDelete &&
            prototype.Status is not (PrototypeStatus.Deleted or PrototypeStatus.Deleting or PrototypeStatus.Archived) &&
            (progress.IsActive || progress.IsFailed || !progress.IsComplete);

        return new JsonResult(new
        {
            showProgress = provisioningProgressService.ShouldShowProgress(prototype, jobs, auditEvents),
            prototypeName = prototype.Name,
            prototypeStatus = prototype.Status.ToString(),
            isActive = progress.IsActive,
            isComplete = progress.IsComplete,
            isFailed = progress.IsFailed,
            errorMessage = progress.ErrorMessage,
            prototypeUrl = progress.PrototypeUrl,
            adminUrl = Url.Page("/Prototypes/Details", new { id }),
            canRetryProvisioning = retry.CanRetryProvisioning,
            canRetryScaffold = retry.CanRetryScaffold,
            canRetryGitHubDeployment = retry.CanRetryGitHubDeployment,
            canAbandonSetup = canAbandon,
            retryBlockedReason = retry.BlockedReason,
            failedTaskId = retry.FailedTaskId,
            retryButtonLabel = SetupRetryEvaluator.GetRetryButtonLabel(retry.FailedTaskId),
            tasks = progress.Tasks.Select(task => new
            {
                id = task.Id,
                label = task.Label,
                description = task.Description,
                status = task.Status
            })
        });
    }

    public static string GetTaskTagClass(string status) => status switch
    {
        "Completed" => "dfe-c-fe-badge dfe-c-fe-badge--success",
        "InProgress" => "dfe-c-fe-badge dfe-c-fe-badge--info",
        "Failed" => "dfe-c-fe-badge dfe-c-fe-badge--danger",
        "Skipped" => "dfe-c-fe-badge dfe-c-fe-badge--muted",
        _ => "dfe-c-fe-badge dfe-c-fe-badge--muted"
    };

    public static string GetSetupStatusBadgeClass(ProvisioningProgressSnapshot progress) =>
        progress.IsFailed
            ? "dfe-c-fe-badge dfe-c-fe-badge--danger"
            : progress.IsComplete
                ? "dfe-c-fe-badge dfe-c-fe-badge--success"
                : progress.IsActive
                    ? "dfe-c-fe-badge dfe-c-fe-badge--info"
                    : "dfe-c-fe-badge dfe-c-fe-badge--muted";

    public static string GetSetupStatusLabel(ProvisioningProgressSnapshot progress) =>
        progress.IsFailed
            ? "Setup failed"
            : progress.IsComplete
                ? "Setup complete"
                : progress.IsActive
                    ? "In progress"
                    : "Waiting to start";

    public static string GetProgressPanelClass(ProvisioningProgressSnapshot progress) =>
        progress.IsFailed
            ? "setup-page__progress-panel--failed"
            : progress.IsComplete
                ? "setup-page__progress-panel--complete"
                : progress.IsActive
                    ? "setup-page__progress-panel--active"
                    : string.Empty;

    public int CompletedTaskCount =>
        Progress.Tasks.Count(task => string.Equals(task.Status, "Completed", StringComparison.Ordinal));

    public int TotalTaskCount => Progress.Tasks.Count;

    public int ProgressPercentage =>
        TotalTaskCount == 0 ? 0 : (int)Math.Round(CompletedTaskCount * 100d / TotalTaskCount);

    public static string GetTaskStatusLabel(string status) => status switch
    {
        "Completed" => "Completed",
        "InProgress" => "In progress",
        "Failed" => "Failed",
        "Skipped" => "Skipped",
        _ => "Not started"
    };

    public string? CurrentStageId =>
        Progress.Tasks.FirstOrDefault(task =>
                string.Equals(task.Status, "InProgress", StringComparison.Ordinal) ||
                string.Equals(task.Status, "Failed", StringComparison.Ordinal))
            ?.Id
        ?? Progress.Tasks.FirstOrDefault(task =>
                string.Equals(task.Status, "Pending", StringComparison.Ordinal))
            ?.Id;

    public string CurrentStageTitle =>
        Progress.IsComplete
            ? "Setup complete"
            : Progress.Tasks.FirstOrDefault(task => string.Equals(task.Id, CurrentStageId, StringComparison.Ordinal))?.Label
              ?? "Getting ready";

    public string CurrentStageExplanation =>
        Progress.IsComplete
            ? "Hosting is ready. You can open the live prototype or manage settings from the details page."
            : ExplainStage(CurrentStageId);

    public static string ExplainStage(string? taskId) => taskId switch
    {
        ProvisioningTasks.Queued =>
            "Your request is in the queue. Prototype Manager is about to start creating the GitHub repository and Azure resources.",
        ProvisioningTasks.GitHubCreateRepository =>
            "A new GitHub repository is being created in the allowed organisation for this prototype.",
        ProvisioningTasks.GitHubScaffoldKit =>
            "The GOV.UK Prototype Kit starter files are being added to the repository so you have a working app to deploy.",
        ProvisioningTasks.AzureResources =>
            "Azure is creating a resource group, App Service plan, and web app to host the prototype with password protection.",
        ProvisioningTasks.GitHubConfigure =>
            "A GitHub Actions workflow and publish profile are being added so pushes can deploy to Azure automatically.",
        ProvisioningTasks.GitHubDeploy =>
            "GitHub Actions is building and publishing the prototype kit to the Azure web app.",
        ProvisioningTasks.SiteVerify => ProvisioningTasks.SiteVerifyDescription,
        _ => "Prototype Manager is preparing the next setup step."
    };
}
