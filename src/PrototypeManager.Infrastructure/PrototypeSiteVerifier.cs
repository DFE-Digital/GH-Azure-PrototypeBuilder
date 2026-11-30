using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class PrototypeSiteVerifier(
    IHttpClientFactory httpClientFactory,
    IOptions<GitHubOptions> githubOptions,
    IOptions<ProvisioningOptions> provisioningOptions,
    ILogger<PrototypeSiteVerifier> logger) : IPrototypeSiteVerifier
{
    public const string HttpClientName = "PrototypeSiteVerifier";

    private readonly GitHubOptions _githubOptions = githubOptions.Value;
    private readonly ProvisioningOptions _provisioningOptions = provisioningOptions.Value;

    public async Task WaitForDeployedContentAsync(
        Guid prototypeId,
        string appName,
        string prototypeUrl,
        IAuditService auditService,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(prototypeUrl))
        {
            throw new InvalidOperationException("Prototype URL is not available for deployment verification.");
        }

        if (!_provisioningOptions.IsAzureMode || !_githubOptions.VerifyDeployedContent)
        {
            await ProvisioningTaskRecorder.RecordCompletedAsync(
                auditService,
                logger,
                prototypeId,
                appName,
                ProvisioningTasks.SiteVerify);

            return;
        }

        var timeout = TimeSpan.FromMinutes(_githubOptions.DeploymentVerificationTimeoutMinutes);
        var pollInterval = TimeSpan.FromSeconds(_githubOptions.DeploymentVerificationPollIntervalSeconds);
        var deadline = DateTimeOffset.UtcNow + timeout;
        var lastResult = PrototypeSiteCheckResult.Unavailable;

        await ProvisioningActivityRecorder.RecordStepAsync(
            auditService,
            logger,
            prototypeId,
            appName,
            $"Testing live URL {prototypeUrl} for password protection.");

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lastResult = await CheckSiteAsync(prototypeUrl, cancellationToken);

            if (lastResult == PrototypeSiteCheckResult.Live)
            {
                await ProvisioningActivityRecorder.RecordStepAsync(
                    auditService,
                    logger,
                    prototypeId,
                    appName,
                    $"Live URL verified at {prototypeUrl} (password protection page detected).");

                await ProvisioningTaskRecorder.RecordCompletedAsync(
                    auditService,
                    logger,
                    prototypeId,
                    appName,
                    ProvisioningTasks.SiteVerify);

                return;
            }

            logger.LogInformation(
                "Prototype URL {PrototypeUrl} is not ready yet ({CheckResult}). Retrying in {PollIntervalSeconds} seconds.",
                prototypeUrl,
                lastResult,
                pollInterval.TotalSeconds);

            await Task.Delay(pollInterval, cancellationToken);
        }

        var hint = lastResult switch
        {
            PrototypeSiteCheckResult.DefaultPage =>
                " Azure is still showing the default App Service page, so the GitHub Actions deploy likely failed or never ran. Check the repository Actions tab for deploy-prototype.yml.",
            PrototypeSiteCheckResult.MissingPasswordPage =>
                " The site responded but the GOV.UK Prototype Kit password page was not detected. Confirm PASSWORD is set on the web app and the kit is running.",
            _ =>
                " The site did not respond successfully. Check the App Service and the repository Actions tab."
        };

        throw new InvalidOperationException(
            $"Prototype URL did not show the password protection page within {timeout.TotalMinutes:0} minutes: {prototypeUrl}.{hint}");
    }

    internal async Task<PrototypeSiteCheckResult> CheckSiteAsync(string prototypeUrl, CancellationToken cancellationToken)
    {
        var httpClient = httpClientFactory.CreateClient(HttpClientName);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, prototypeUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", "PrototypeManager/1.0");

            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                cancellationToken);

            if (response.StatusCode is not HttpStatusCode.OK and not HttpStatusCode.Unauthorized)
            {
                return PrototypeSiteCheckResult.Unavailable;
            }

            var html = await response.Content.ReadAsStringAsync(cancellationToken);

            return PrototypeSiteChecker.Check(html, responseAvailable: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Per-request HttpClient timeout — keep polling until the overall deadline.
            logger.LogInformation(
                "Prototype URL {PrototypeUrl} timed out while checking readiness.",
                prototypeUrl);
            return PrototypeSiteCheckResult.Unavailable;
        }
        catch (HttpRequestException exception)
        {
            logger.LogInformation(
                exception,
                "Prototype URL {PrototypeUrl} was unreachable while checking readiness.",
                prototypeUrl);
            return PrototypeSiteCheckResult.Unavailable;
        }
    }

    internal async Task<bool> HasDeployedContentAsync(string prototypeUrl, CancellationToken cancellationToken) =>
        await CheckSiteAsync(prototypeUrl, cancellationToken) == PrototypeSiteCheckResult.Live;
}
