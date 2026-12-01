using PrototypeManager.Domain;

namespace PrototypeManager.Application;

public interface IPrototypeService
{
    Task<Prototype> CreateAsync(CreatePrototypeRequest request, string actorEmail);
    Task<Prototype> CreateScaffoldedAsync(CreateScaffoldedPrototypeRequest request, string actorEmail);
    Task<Prototype?> GetAsync(Guid id);
    Task<Prototype?> GetAccessibleAsync(Guid id, string email, bool isAdmin, bool isSupport);
    Task<IReadOnlyList<Prototype>> GetForUserAsync(string email);
    Task<IReadOnlyList<Prototype>> GetForTeamAsync(string team);
    Task<IReadOnlyList<Prototype>> GetAllAsync();
    Task<IReadOnlyList<Prototype>> GetVisibleAsync(string email, bool isAdmin, bool isSupport);
    Task<IReadOnlyList<Prototype>> GetExpiringSoonAsync(int withinDays = 14);
    Task<IReadOnlyList<Prototype>> GetExpiringSoonAsync(string email, bool isAdmin, bool isSupport, int withinDays = 14);
    Task<IReadOnlyList<Prototype>> GetFailedAsync();
    Task<IReadOnlyList<Prototype>> GetFailedAsync(string email, bool isAdmin, bool isSupport);
    Task<IReadOnlyList<ProvisioningJob>> GetJobsAsync(Guid prototypeId);
    Task<IReadOnlyList<ProvisioningJob>> GetAllJobsAsync();
    Task<IReadOnlyList<AuditEvent>> GetAuditEventsAsync(Guid prototypeId);
    Task<IReadOnlyList<ExceptionRequest>> GetExceptionRequestsAsync();
    Task<IReadOnlyList<ExceptionRequest>> GetExceptionRequestsForPrototypeAsync(Guid prototypeId);
    Task<IReadOnlyList<OrphanedGitHubRepository>> GetOrphanedGitHubRepositoriesAsync();
    Task MarkTrackedGitHubRepositoryClearedAsync(Guid trackedRepositoryId, string actorEmail);
    Task<ExceptionRequest> RequestHigherPlanAsync(
        Guid prototypeId,
        string requestedSku,
        string reason,
        string actorEmail,
        bool isAdmin,
        bool isSupport);
    Task SetTemporarySkuAsync(Guid prototypeId, string sku, DateTimeOffset until, string actorEmail);
    Task RevertTemporarySkuAsync(Guid prototypeId, string actorEmail);
    Task ProcessExpiredTemporarySkusAsync(CancellationToken cancellationToken = default);
    Task ExtendExpiryAsync(Guid id, DateTimeOffset newExpiryDate, string actorEmail);
    Task ChangePasswordAsync(Guid id, string newPassword, string actorEmail);
    Task ArchiveAsync(Guid id, string actorEmail);
    Task DeleteAsync(Guid id, string actorEmail);
    /// <summary>
    /// Cancels in-flight setup jobs, removes Azure resources created for this prototype
    /// (even if Create never finished), and queues deletion of the Prototype Manager entry.
    /// GitHub repositories are left for manual cleanup.
    /// </summary>
    Task AbandonSetupAsync(Guid id, string actorEmail);
    Task RetryProvisioningAsync(Guid id, string actorEmail);
    Task RetryScaffoldGitHubRepositoryAsync(Guid id, string actorEmail);
    Task ConfigureGitHubDeploymentAsync(Guid id, string actorEmail);
    Task<string?> GetPrototypePasswordAsync(Guid id, string actorEmail, bool isAdmin, bool isSupport);
    Task<IReadOnlyList<PrototypeContact>> GetContactsAsync(Guid prototypeId);
    Task AddManagerAsync(Guid prototypeId, string email, string actorEmail, bool isAdmin, bool isSupport);
    Task RemoveManagerAsync(Guid prototypeId, Guid contactId, string actorEmail, bool isAdmin, bool isSupport);
    Task TransferOwnershipAsync(Guid prototypeId, string newOwnerEmail, string actorEmail, bool isAdmin, bool isSupport);
    Task UpdateDeputyOwnerAsync(Guid prototypeId, string deputyOwnerEmail, string actorEmail, bool isAdmin, bool isSupport);
    Task UpdateBusinessAreaAsync(Guid id, Guid businessAreaId, string actorEmail, bool isAdmin, bool isSupport);
    Task UpdateCompassWorkItemAsync(Guid id, int? workItemId, string actorEmail, bool isAdmin, bool isSupport);
    Task UpdateCompassProductAsync(Guid id, string? productId, string actorEmail, bool isAdmin, bool isSupport);
    Task StartWebAppAsync(Guid id, string actorEmail, bool isAdmin, bool isSupport);
    Task StopWebAppAsync(Guid id, string actorEmail, bool isAdmin, bool isSupport);
}

public enum WebAppPowerState
{
    Unknown,
    Running,
    Stopped,
    Starting
}

public sealed class WebAppRuntimeStatus
{
    public WebAppPowerState PowerState { get; init; }
    public string Label { get; init; } = string.Empty;
    public bool CanStart { get; init; }
    public bool CanStop { get; init; }
}

public interface IPrototypeWebAppRuntimeService
{
    Task<WebAppRuntimeStatus> GetStatusAsync(Prototype prototype, CancellationToken cancellationToken = default);
    Task StartAsync(Prototype prototype, CancellationToken cancellationToken = default);
    Task StopAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public enum PrototypeSiteAvailability
{
    Unavailable,
    Ready
}

public interface IPrototypeSiteAvailabilityChecker
{
    Task<PrototypeSiteAvailability> CheckAsync(string prototypeUrl, CancellationToken cancellationToken = default);
}

public interface IPrototypeAppSettingsService
{
    Task<IReadOnlyList<PrototypeAppSettingView>> GetSettingsAsync(Guid prototypeId, string actorEmail, bool isAdmin, bool isSupport);
    Task<string?> GetSettingValueAsync(Guid prototypeId, string key, string actorEmail, bool isAdmin, bool isSupport);
    Task SetSettingAsync(Guid prototypeId, string key, string value, string actorEmail, bool isAdmin, bool isSupport);
    Task RemoveSettingAsync(Guid prototypeId, string key, string actorEmail, bool isAdmin, bool isSupport);
    Task SyncSettingsAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public static class AppSettingSyncStatuses
{
    public const string Pending = "pending";
    public const string Syncing = "syncing";
    public const string Synced = "synced";
    public const string Failed = "failed";
}

public sealed class PrototypeAppSettingView
{
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsEditable { get; init; }
    public bool IsSecret { get; init; }
    public bool IsPendingSync =>
        string.Equals(SyncStatus, AppSettingSyncStatuses.Pending, StringComparison.Ordinal) ||
        string.Equals(SyncStatus, AppSettingSyncStatuses.Syncing, StringComparison.Ordinal);
    public string SyncStatus { get; init; } = AppSettingSyncStatuses.Synced;
}

public interface IGitHubRepositoryValidator
{
    Task ValidateRepositoryAccessAsync(string repositoryUrl, CancellationToken cancellationToken = default);
}

public interface IGitHubRepositoryScaffoldService
{
    Task ScaffoldAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public interface IGitHubRepositoryDeletionService
{
    Task<string?> DeleteScaffoldedRepositoryAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public interface IGitHubTokenIdentityService
{
    Task<string?> TryGetAuthenticatedLoginAsync(CancellationToken cancellationToken = default);
    Task<string> ResolveRepositoryOwnerAsync(string selectedOwner, CancellationToken cancellationToken = default);
}

public interface IAccessManagementService
{
    Task<IReadOnlyList<BusinessArea>> GetVisibleBusinessAreasAsync(string email, bool isAdmin);
    Task<IReadOnlyList<BusinessAreaSummary>> GetVisibleBusinessAreaSummariesAsync(string email, bool isAdmin);
    Task<IReadOnlyList<AppUserAccessRecord>> GetUsersAsync();
    Task<IReadOnlyList<AppUserAccessRecord>> GetAdminsAsync();
    Task<bool> HasPrototypeManagerAdminAsync();
    Task BootstrapFirstAdminAsync(string email, string displayName);
    Task SaveUserAccessAsync(UpdateUserAccessRequest request, string actorEmail);
    Task SetPrototypeManagerAdminAsync(SetPrototypeManagerAdminRequest request, string actorEmail);
    Task RemovePrototypeManagerAdminAsync(string email, string actorEmail);
    Task<UserAccessRemovalPreview> GetUserAccessRemovalPreviewAsync(string email);
    Task RevokeUserAccessAsync(string email, string actorEmail);
}

public interface IPrototypeProvisioner
{
    Task<ProvisioningResult> CreatePrototypeAsync(Prototype prototype, string prototypePassword, CancellationToken cancellationToken = default);
    Task<ProvisioningResult> UpdatePasswordAsync(Prototype prototype, string prototypePassword, CancellationToken cancellationToken = default);
    Task DeletePrototypeAsync(
        Prototype prototype,
        CancellationToken cancellationToken = default,
        bool forceAzureCleanup = false);
}

public interface ICostControlPolicy
{
    Task ValidateCreateRequestAsync(CreatePrototypeRequest request);
    Task ValidateScaffoldedCreateRequestAsync(CreateScaffoldedPrototypeRequest request);
    Task ValidatePrototypeAsync(Prototype prototype);
}

public interface IAuditService
{
    Task RecordAsync(Guid? prototypeId, string actorEmail, string action, string details);
}

public interface IJobSecretStore
{
    Task<string> SaveAsync(string secret);
    Task<string?> GetAsync(string reference);
    Task RemoveAsync(string reference);
}

public interface IDeploymentWorkflowGenerator
{
    string Generate(Prototype prototype, DeploymentWorkflowOptions? options = null);
}

public interface IGitHubDeploymentService
{
    Task<GitHubDeploymentResult> ConfigureAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public interface IGitHubRepositoryDeployService
{
    Task<GitHubRepositoryDeploySnapshot> GetSnapshotAsync(
        string repositoryUrl,
        int commitLimit = 12,
        int workflowRunLimit = 8,
        CancellationToken cancellationToken = default);

    Task<GitHubRollbackResult> RollbackToCommitAsync(
        string repositoryUrl,
        string commitSha,
        CancellationToken cancellationToken = default);
}

public sealed class GitHubRepositoryDeploySnapshot
{
    public string Branch { get; init; } = string.Empty;
    public string? HeadSha { get; init; }
    public string? ActionsUrl { get; init; }
    public IReadOnlyList<GitHubCommitSummary> Commits { get; init; } = [];
    public IReadOnlyList<GitHubWorkflowRunSummary> WorkflowRuns { get; init; } = [];
    public string? ErrorMessage { get; init; }
}

public sealed class GitHubCommitSummary
{
    public required string Sha { get; init; }
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public required string Message { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public DateTimeOffset? CommittedAt { get; init; }
    public string HtmlUrl { get; init; } = string.Empty;
    public bool IsHead { get; init; }
}

public sealed class GitHubWorkflowRunSummary
{
    public long Id { get; init; }
    public required string Name { get; init; }
    public required string Status { get; init; }
    public string? Conclusion { get; init; }
    public string Branch { get; init; } = string.Empty;
    public string HeadSha { get; init; } = string.Empty;
    public string ShortHeadSha => HeadSha.Length >= 7 ? HeadSha[..7] : HeadSha;
    public string DisplayTitle { get; init; } = string.Empty;
    public string HtmlUrl { get; init; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public bool IsInProgress =>
        string.Equals(Status, "queued", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "in_progress", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "pending", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "waiting", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "requested", StringComparison.OrdinalIgnoreCase);
}

public sealed class GitHubRollbackResult
{
    public required bool Succeeded { get; init; }
    public string Branch { get; init; } = string.Empty;
    public string CommitSha { get; init; } = string.Empty;
    public string? ActionsUrl { get; init; }
    public string? ErrorMessage { get; init; }
}

public interface IPrototypeSiteVerifier
{
    Task WaitForDeployedContentAsync(
        Guid prototypeId,
        string appName,
        string prototypeUrl,
        IAuditService auditService,
        CancellationToken cancellationToken = default);
}

public interface IProvisioningProgressService
{
    ProvisioningProgressSnapshot Build(
        Prototype prototype,
        IReadOnlyList<ProvisioningJob> jobs,
        IReadOnlyList<AuditEvent> auditEvents);

    bool ShouldShowProgress(
        Prototype prototype,
        IReadOnlyList<ProvisioningJob> jobs,
        IReadOnlyList<AuditEvent> auditEvents);
}

public interface IGitHubAccessValidator
{
    Task ValidateForRepositoryAsync(string repositoryUrl, CancellationToken cancellationToken = default);
}

public sealed class DeploymentWorkflowOptions
{
    public bool UsePublishProfile { get; set; }
}

public sealed class GitHubDeploymentResult
{
    public bool Succeeded { get; init; }
    public string? WorkflowFilePath { get; init; }
    public string? CommitUrl { get; init; }
    public string? WorkflowRunUrl { get; init; }
    public string? Message { get; init; }
}

public sealed class CreatePrototypeRequest
{
    public string AppName { get; set; } = string.Empty;
    public Guid BusinessAreaId { get; set; }
    public string Project { get; set; } = string.Empty;
    public string GitHubRepositoryUrl { get; set; } = string.Empty;
    public string PrototypePassword { get; set; } = string.Empty;
    public bool DeclarationAgreed { get; set; }
}

public sealed class CreateScaffoldedPrototypeRequest
{
    public string ProductName { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public Guid BusinessAreaId { get; set; }
    public string GitHubOrganisation { get; set; } = string.Empty;
    public string GitHubRepositoryName { get; set; } = string.Empty;
    public int? CompassWorkItemId { get; set; }
    public string? CompassProductId { get; set; }
    public string PrototypePassword { get; set; } = string.Empty;
    public bool DeclarationAgreed { get; set; }
    public string Branding { get; set; } = PrototypeBranding.GovUk;
    public List<string> ScaffoldPages { get; set; } = [];
}

public sealed class CompassApiOptions
{
    public const string SectionName = "CompassApi";

    public string BaseUrl { get; set; } = "https://compass.education.gov.uk";
    public string ApiToken { get; set; } = string.Empty;
    public int CatalogCacheSeconds { get; set; } = 300;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(ApiToken);
}

public sealed class NotifyOptions
{
    public const string SectionName = "Notify";

    public string ApiKey { get; set; } = string.Empty;
    public string PrototypeReadyTemplateId { get; set; } = string.Empty;
    public string HelpEmail { get; set; } = "design.ops@education.gov.uk";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(PrototypeReadyTemplateId);
}

public interface IPrototypeReadyNotifier
{
    Task NotifyPrototypeReadyAsync(
        Prototype prototype,
        string? prototypePassword,
        CancellationToken cancellationToken = default);
}

public interface IExceptionRequestNotifier
{
    Task NotifyExceptionRequestedAsync(
        Prototype prototype,
        ExceptionRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record FeatureSuggestion(
    string Feature,
    string Problem,
    string SuggestedBy);

public interface IFeatureSuggestionNotifier
{
    Task NotifyFeatureSuggestedAsync(
        FeatureSuggestion suggestion,
        CancellationToken cancellationToken = default);
}

public interface IAppServicePlanSkuService
{
    /// <summary>
    /// Moves the web app onto a dedicated paid plan (temporary escalation). Does not change shared Free pool plans.
    /// </summary>
    Task EscalateToDedicatedPlanAsync(Prototype prototype, string sku, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the web app back onto a shared Free pool plan and removes any dedicated escalation plan.
    /// </summary>
    Task RevertToFreePoolAsync(Prototype prototype, CancellationToken cancellationToken = default);
}

public sealed class OrphanedGitHubRepository
{
    public Guid Id { get; init; }
    public Guid? PrototypeId { get; init; }
    public string RepositoryUrl { get; init; } = string.Empty;
    public string Owner { get; init; } = string.Empty;
    public string RepositoryName { get; init; } = string.Empty;
    public string PrototypeName { get; init; } = string.Empty;
    public string CreatedBy { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public string Reason { get; init; } = string.Empty;
}

public sealed class CompassWorkItemOption
{
    public int Id { get; init; }
    public string ProjectCode { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string DisplayName => Title;
}

public sealed class CompassProductOption
{
    public string Id { get; init; } = string.Empty;
    public int UniqueId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string BusinessAreaSummary { get; init; } = string.Empty;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(BusinessAreaSummary)
            ? Name
            : $"{Name} ({BusinessAreaSummary})";
}

public interface ICompassCatalogService
{
    bool IsConfigured { get; }
    Task<IReadOnlyList<CompassWorkItemOption>> GetActiveWorkItemsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CompassProductOption>> GetProductsAsync(CancellationToken cancellationToken = default);
    Task<CompassWorkItemOption?> FindWorkItemAsync(int id, CancellationToken cancellationToken = default);
    Task<CompassProductOption?> FindProductAsync(string id, CancellationToken cancellationToken = default);
}

public interface IGitHubRepositoryAvailability
{
    Task<bool> ExistsAsync(string owner, string repositoryName, CancellationToken cancellationToken = default);
}

public sealed class GitHubOptions
{
    public const string SectionName = "GitHub";

    public bool ValidateWithApi { get; set; }

    /// <summary>Preferred auth: GitHub App ID (e.g. DDT Prototype Manager).</summary>
    public long AppId { get; set; }

    /// <summary>GitHub App installation ID for the organisation.</summary>
    public long InstallationId { get; set; }

    /// <summary>PEM private key for the GitHub App (use \n for newlines in JSON).</summary>
    public string PrivateKey { get; set; } = string.Empty;

    /// <summary>Optional path to a PEM private key file. Used when PrivateKey is empty.</summary>
    public string PrivateKeyPath { get; set; } = string.Empty;

    /// <summary>Legacy fallback auth when App credentials are not configured.</summary>
    public string PersonalAccessToken { get; set; } = string.Empty;

    public string ApiBaseUrl { get; set; } = "https://api.github.com";
    public bool AutoConfigureDeployment { get; set; } = true;
    public string WorkflowBranch { get; set; } = "main";
    public string WorkflowFileName { get; set; } = "deploy-prototype.yml";
    public bool TriggerInitialDeployment { get; set; } = true;
    public bool VerifyDeployedContent { get; set; } = true;
    public int DeploymentVerificationTimeoutMinutes { get; set; } = 10;
    public int DeploymentVerificationPollIntervalSeconds { get; set; } = 5;
    public string PublishProfileSecretName { get; set; } = "AZURE_WEBAPP_PUBLISH_PROFILE";
    public string PrototypeKitVersion { get; set; } = "13";

    /// <summary>GitHub usernames invited as collaborators on every newly created prototype repository.</summary>
    public List<string> DefaultCollaborators { get; set; } = [];

    /// <summary>Permission granted to <see cref="DefaultCollaborators"/> on organisation repositories (pull, triage, push, maintain, admin).</summary>
    public string DefaultCollaboratorPermission { get; set; } = "admin";

    public bool HasGitHubAppCredentials =>
        AppId > 0 &&
        InstallationId > 0 &&
        (!string.IsNullOrWhiteSpace(PrivateKey) || !string.IsNullOrWhiteSpace(PrivateKeyPath));

    public bool IsConfigured =>
        HasGitHubAppCredentials || !string.IsNullOrWhiteSpace(PersonalAccessToken);
}

public sealed class ProvisioningResult
{
    public string ResourceGroupName { get; init; } = string.Empty;
    public string AppServicePlanName { get; init; } = string.Empty;
    public string WebAppName { get; init; } = string.Empty;
    public string PrototypeUrl { get; init; } = string.Empty;
}

public sealed class CostControlOptions
{
    public List<string> AllowedRegions { get; set; } = ["westeurope"];
    public List<string> AllowedSkus { get; set; } = ["F1"];
    public string AllowedRuntime { get; set; } = "NODE|24-lts";
    public int MaximumExpiryDays { get; set; } = 365;
    public bool RequireOwner { get; set; } = true;
    public bool RequireDeputyOwner { get; set; } = false;
    public bool RequireNoRealUserData { get; set; } = true;
    public bool RequireNotProduction { get; set; } = true;
}

public sealed class ProvisioningOptions
{
    public const string SectionName = "Provisioning";

    public string Mode { get; set; } = "Mock";
    public string AzureSubscriptionId { get; set; } = string.Empty;
    public string Location { get; set; } = "westeurope";
    public string CompiledTemplatePath { get; set; } = "infra/compiled/prototype-hosting.json";
    /// <summary>Resource group that holds shared Free App Service plans.</summary>
    public string AppServicePlanPoolResourceGroupName { get; set; } =
        Domain.PrototypeResourceNaming.FreePlanPoolResourceGroupName;

    public bool IsAzureMode => string.Equals(Mode, "Azure", StringComparison.OrdinalIgnoreCase);
}

public sealed class AppServicePlanAssignment
{
    public required string PlanName { get; init; }
    public required string PlanResourceGroupName { get; init; }
    public required string PlanResourceId { get; init; }
}

public interface IFreeAppServicePlanPool
{
    Task<AppServicePlanAssignment> AllocateAsync(CancellationToken cancellationToken = default);
}

public sealed class DevelopmentUserOptions
{
    public const string SectionName = "DevelopmentUser";

    public bool Enabled { get; set; } = true;
    public string Email { get; set; } = "prototype.owner@education.gov.uk";
    public string DisplayName { get; set; } = string.Empty;
    public string Team { get; set; } = "DesignOps";
    public string Directorate { get; set; } = "Digital";
    public List<string> Roles { get; set; } = [AppRoles.User, AppRoles.Admin];
    public List<string> AssignedBusinessAreas { get; set; } = [];
}

public sealed class BusinessAreaSummary
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public int PrototypeCount { get; init; }
    public int UserCount { get; init; }
}

public sealed class AppUserAccessRecord
{
    public string Email { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string? EntraObjectId { get; init; }
    public bool HasSignedIn => !string.IsNullOrWhiteSpace(EntraObjectId) || LastSignedInAt is not null;
    public DateTimeOffset? LastSignedInAt { get; init; }
    public bool IsAdmin { get; init; }
    public int PrototypeAccessCount { get; init; }
    public IReadOnlyList<Guid> BusinessAreaIds { get; init; } = [];
    public IReadOnlyList<string> BusinessAreaNames { get; init; } = [];
}

public sealed class UpdateUserAccessRequest
{
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsAdmin { get; set; }
    public List<Guid> BusinessAreaIds { get; set; } = [];
}

public sealed class SetPrototypeManagerAdminRequest
{
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class UserPrototypeAccessItem
{
    public Guid PrototypeId { get; init; }
    public string PrototypeName { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string PlannedAction { get; init; } = string.Empty;
}

public sealed class UserAccessRemovalPreview
{
    public string Email { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsAdmin { get; init; }
    public bool HasAppUserRecord { get; init; }
    public IReadOnlyList<string> BusinessAreaNames { get; init; } = [];
    public IReadOnlyList<UserPrototypeAccessItem> PrototypeAccess { get; init; } = [];
    public IReadOnlyList<UserPrototypeAccessItem> BlockedOwnership { get; init; } = [];
    public bool CanRevoke { get; init; }
}

public interface IGitHubOrganisationService
{
    Task<IReadOnlyList<GitHubOrganisation>> GetAllAsync();
    Task ValidateRepositoryUrlAsync(string repositoryUrl, CancellationToken cancellationToken = default);
    Task ValidateOwnerAsync(string owner, CancellationToken cancellationToken = default);
    Task AddAsync(string nameOrUrl, string actorEmail);
    Task RemoveAsync(Guid id, string actorEmail);
}

public sealed record GitHubRepositorySearchResult(
    string Name,
    string FullName,
    string HtmlUrl);

public interface IGitHubRepositorySearchService
{
    Task<IReadOnlyList<GitHubRepositorySearchResult>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);
}

public enum PrototypeCodebaseSupport
{
    Supported,
    Unsupported,
    Unknown
}

public sealed record PrototypeCodebaseAssessment(
    PrototypeCodebaseSupport Support,
    string Summary,
    string? KitVersion = null,
    string? GovUkFrontendVersion = null,
    string? LatestGovUkFrontendVersion = null,
    bool? IsGovUkFrontendBehind = null);

public interface IGitHubPrototypeCodebaseAssessor
{
    Task<PrototypeCodebaseAssessment> AssessAsync(
        string repositoryUrl,
        CancellationToken cancellationToken = default);
}

public interface IOperationsMetricsService
{
    Task<OperationsMetricsReport> GetReportAsync(CancellationToken cancellationToken = default);
}

public interface IPrototypePerformanceInsightsService
{
    Task<PrototypePerformanceReport> GetReportAsync(
        Guid? prototypeId = null,
        CancellationToken cancellationToken = default);
}

public interface IBrowserAlertsService
{
    Task<BrowserAlertsTokenStatus> GetTokenStatusAsync(string email, CancellationToken cancellationToken = default);
    Task<string> CreateOrRotateTokenAsync(string email, string? displayName, CancellationToken cancellationToken = default);
    Task RevokeTokenAsync(string email, CancellationToken cancellationToken = default);
    Task<BrowserAlertsFeed?> GetAlertsForTokenAsync(string token, CancellationToken cancellationToken = default);
}

public sealed class BrowserAlertsTokenStatus
{
    public bool HasToken { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
}

public sealed class BrowserAlertsFeed
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public required string Email { get; init; }
    public IReadOnlyList<BrowserAlertItem> Alerts { get; init; } = [];
}

public sealed class BrowserAlertItem
{
    public required string Id { get; init; }
    public required Guid PrototypeId { get; init; }
    public required string PrototypeName { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    public required string Path { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}

public sealed class OperationsMetricsReport
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public required DurationSummary CreateDuration { get; init; }
    public required DurationSummary ChangeProcessingDuration { get; init; }
    public IReadOnlyList<JobTypeDurationSummary> ChangeDurationsByType { get; init; } = [];
    public IReadOnlyList<CreateDurationSample> RecentCreates { get; init; } = [];
    public int ActiveUsersLast7Days { get; init; }
    public int ActiveUsersLast30Days { get; init; }
    public int UsersMakingChangesLast7Days { get; init; }
    public int UsersMakingChangesLast30Days { get; init; }
    public IReadOnlyList<UserActivityRow> TopUsersMakingChanges { get; init; } = [];
}

public sealed class DurationSummary
{
    public int SampleCount { get; init; }
    public TimeSpan? Average { get; init; }
    public TimeSpan? Median { get; init; }
    public TimeSpan? P95 { get; init; }
    public TimeSpan? Min { get; init; }
    public TimeSpan? Max { get; init; }
}

public sealed class JobTypeDurationSummary
{
    public required string JobType { get; init; }
    public required DurationSummary Duration { get; init; }
}

public sealed class CreateDurationSample
{
    public Guid PrototypeId { get; init; }
    public required string PrototypeName { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public TimeSpan Duration { get; init; }
}

public sealed class UserActivityRow
{
    public required string Email { get; init; }
    public int ChangeCountLast30Days { get; init; }
    public DateTimeOffset? LastChangeAt { get; init; }
    public DateTimeOffset? LastSignedInAt { get; init; }
}

public sealed class PrototypePerformanceReport
{
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public int LookbackDays { get; init; } = 7;
    public bool AzureModeEnabled { get; init; }
    public string? StatusMessage { get; init; }
    public IReadOnlyList<PrototypePerformanceOption> Prototypes { get; init; } = [];
    public Guid? SelectedPrototypeId { get; init; }
    public PrototypePerformanceSnapshot? Selected { get; init; }
    public IReadOnlyList<PrototypePerformanceSnapshot> FleetSummaries { get; init; } = [];
}

public sealed class PrototypePerformanceOption
{
    public Guid Id { get; init; }
    public required string Name { get; init; }
    public required string WebAppName { get; init; }
}

public sealed class PrototypePerformanceSnapshot
{
    public Guid PrototypeId { get; set; }
    public required string PrototypeName { get; set; }
    public required string WebAppName { get; set; }
    public string? AppInsightsResourceId { get; set; }
    public bool AppInsightsAvailable { get; set; }
    public string? ErrorMessage { get; set; }
    public long Users { get; set; }
    public long Sessions { get; set; }
    public long PageViews { get; set; }
    public long FailedRequests { get; set; }
    public IReadOnlyList<NamedCountRow> Browsers { get; set; } = [];
    public IReadOnlyList<NamedCountRow> TopPages { get; set; } = [];
}

public sealed class NamedCountRow
{
    public required string Name { get; init; }
    public long Count { get; init; }
}

public interface IPrototypeAppServiceQuotaService
{
    Task<PrototypeAppServiceQuotaReport> GetReportAsync(
        Prototype prototype,
        CancellationToken cancellationToken = default);
}

public sealed class PrototypeAppServiceQuotaReport
{
    public bool Available { get; init; }
    public string? StatusMessage { get; init; }
    public string? Sku { get; init; }
    public bool IsFreeTier { get; init; }
    public IReadOnlyList<PrototypeAppServiceQuotaItem> Items { get; init; } = [];
}

public sealed class PrototypeAppServiceQuotaItem
{
    /// <summary>Free plan daily CPU allowance shown in Prototype Manager (matches Azure Free tier).</summary>
    public const double FreeCpuDayMinutes = 60d;

    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string UsageDisplay { get; init; }
    public required string LimitDisplay { get; init; }
    public required string ResetDisplay { get; init; }
    public double CurrentValue { get; init; }
    public double Limit { get; init; }
    public string Unit { get; init; } = string.Empty;
    public DateTimeOffset? NextResetOn { get; init; }
    public string? HelpText { get; init; }
    public double? PercentUsed =>
        Limit > 0 ? Math.Min(100d, Math.Round(CurrentValue / Limit * 100d, 1)) : null;

    public bool IsCpuDay =>
        Key.Equals("CpuTime", StringComparison.OrdinalIgnoreCase);

    /// <summary>Usage against the fixed 60-minute Free daily CPU allowance.</summary>
    public double CpuDayPercentUsed =>
        Math.Min(100d, Math.Round(Math.Max(0d, CurrentValue) / FreeCpuDayMinutes * 100d, 1));

    public string CpuDayToneClass =>
        CpuDayPercentUsed > 80d
            ? "prototype-quota-meter__fill--danger"
            : CpuDayPercentUsed > 60d
                ? "prototype-quota-meter__fill--warning"
                : "prototype-quota-meter__fill--ok";
}
