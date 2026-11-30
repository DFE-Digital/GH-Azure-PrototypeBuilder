using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrototypeManager.Application;

namespace PrototypeManager.Infrastructure;

internal sealed class GitHubRepositoryDeployService(
    GitHubApiClient gitHubApiClient,
    IOptions<GitHubOptions> githubOptions,
    ILogger<GitHubRepositoryDeployService> logger) : IGitHubRepositoryDeployService
{
    private readonly GitHubOptions _githubOptions = githubOptions.Value;

    public async Task<GitHubRepositoryDeploySnapshot> GetSnapshotAsync(
        string repositoryUrl,
        int commitLimit = 12,
        int workflowRunLimit = 8,
        CancellationToken cancellationToken = default)
    {
        if (!_githubOptions.IsConfigured || string.IsNullOrWhiteSpace(repositoryUrl))
        {
            return new GitHubRepositoryDeploySnapshot
            {
                ErrorMessage = "GitHub is not configured, so live repository activity cannot be loaded."
            };
        }

        try
        {
            var (owner, repository) = GitHubRepositoryValidator.ParseRepositoryUrl(repositoryUrl);
            var (_, workflowBranch) = await GitHubRepositoryMetadata.ResolveWorkflowBranchAsync(
                gitHubApiClient,
                _githubOptions,
                owner,
                repository,
                cancellationToken);

            var branch = string.IsNullOrWhiteSpace(workflowBranch)
                ? _githubOptions.WorkflowBranch
                : workflowBranch;

            var commits = await ListCommitsAsync(owner, repository, branch, commitLimit, cancellationToken);
            var runs = await ListWorkflowRunsAsync(owner, repository, workflowRunLimit, cancellationToken);

            return new GitHubRepositoryDeploySnapshot
            {
                Branch = branch,
                HeadSha = commits.FirstOrDefault()?.Sha,
                ActionsUrl = $"https://github.com/{owner}/{repository}/actions",
                Commits = commits,
                WorkflowRuns = runs
            };
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed to load GitHub deploy snapshot for {RepositoryUrl}.", repositoryUrl);
            return new GitHubRepositoryDeploySnapshot
            {
                ErrorMessage = exception.Message
            };
        }
    }

    public async Task<GitHubRollbackResult> RollbackToCommitAsync(
        string repositoryUrl,
        string commitSha,
        CancellationToken cancellationToken = default)
    {
        if (!_githubOptions.IsConfigured)
        {
            return new GitHubRollbackResult
            {
                Succeeded = false,
                ErrorMessage = "GitHub is not configured."
            };
        }

        if (string.IsNullOrWhiteSpace(commitSha) || commitSha.Length < 7)
        {
            return new GitHubRollbackResult
            {
                Succeeded = false,
                ErrorMessage = "Choose a valid commit to roll back to."
            };
        }

        try
        {
            var (owner, repository) = GitHubRepositoryValidator.ParseRepositoryUrl(repositoryUrl);
            var (_, workflowBranch) = await GitHubRepositoryMetadata.ResolveWorkflowBranchAsync(
                gitHubApiClient,
                _githubOptions,
                owner,
                repository,
                cancellationToken);

            var branch = string.IsNullOrWhiteSpace(workflowBranch)
                ? _githubOptions.WorkflowBranch
                : workflowBranch;

            var baseUrl = _githubOptions.ApiBaseUrl.TrimEnd('/');
            using var response = await gitHubApiClient.SendAsync(
                new HttpMethod("PATCH"),
                $"{baseUrl}/repos/{owner}/{repository}/git/refs/heads/{Uri.EscapeDataString(branch)}",
                JsonContent.Create(new
                {
                    sha = commitSha.Trim(),
                    force = true
                }),
                cancellationToken);

            await gitHubApiClient.EnsureSuccessAsync(
                response,
                $"roll back {owner}/{repository}:{branch} to {commitSha}",
                cancellationToken);

            logger.LogInformation(
                "Rolled back {Owner}/{Repository}:{Branch} to commit {CommitSha}.",
                owner,
                repository,
                branch,
                commitSha);

            return new GitHubRollbackResult
            {
                Succeeded = true,
                Branch = branch,
                CommitSha = commitSha.Trim(),
                ActionsUrl = $"https://github.com/{owner}/{repository}/actions"
            };
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Failed to roll back {RepositoryUrl} to {CommitSha}.",
                repositoryUrl,
                commitSha);

            return new GitHubRollbackResult
            {
                Succeeded = false,
                CommitSha = commitSha.Trim(),
                ErrorMessage = exception.Message
            };
        }
    }

    private async Task<IReadOnlyList<GitHubCommitSummary>> ListCommitsAsync(
        string owner,
        string repository,
        string branch,
        int limit,
        CancellationToken cancellationToken)
    {
        var baseUrl = _githubOptions.ApiBaseUrl.TrimEnd('/');
        var perPage = Math.Clamp(limit, 1, 30);
        using var response = await gitHubApiClient.SendAsync(
            HttpMethod.Get,
            $"{baseUrl}/repos/{owner}/{repository}/commits?sha={Uri.EscapeDataString(branch)}&per_page={perPage}",
            cancellationToken: cancellationToken);

        await gitHubApiClient.EnsureSuccessAsync(
            response,
            $"list commits for {owner}/{repository}",
            cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var commits = new List<GitHubCommitSummary>();
        var isFirst = true;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var sha = item.TryGetProperty("sha", out var shaElement) ? shaElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(sha))
            {
                continue;
            }

            var commit = item.TryGetProperty("commit", out var commitElement) ? commitElement : default;
            var message = commit.ValueKind == JsonValueKind.Object &&
                          commit.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString() ?? string.Empty
                : string.Empty;

            var authorName = string.Empty;
            DateTimeOffset? committedAt = null;
            if (commit.ValueKind == JsonValueKind.Object &&
                commit.TryGetProperty("author", out var authorElement) &&
                authorElement.ValueKind == JsonValueKind.Object)
            {
                authorName = authorElement.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString() ?? string.Empty
                    : string.Empty;

                if (authorElement.TryGetProperty("date", out var dateElement) &&
                    dateElement.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(dateElement.GetString(), out var parsed))
                {
                    committedAt = parsed;
                }
            }

            var htmlUrl = item.TryGetProperty("html_url", out var htmlUrlElement)
                ? htmlUrlElement.GetString() ?? string.Empty
                : string.Empty;

            commits.Add(new GitHubCommitSummary
            {
                Sha = sha,
                Message = FirstLine(message),
                AuthorName = authorName,
                CommittedAt = committedAt,
                HtmlUrl = htmlUrl,
                IsHead = isFirst
            });

            isFirst = false;
        }

        return commits;
    }

    private async Task<IReadOnlyList<GitHubWorkflowRunSummary>> ListWorkflowRunsAsync(
        string owner,
        string repository,
        int limit,
        CancellationToken cancellationToken)
    {
        var baseUrl = _githubOptions.ApiBaseUrl.TrimEnd('/');
        var perPage = Math.Clamp(limit, 1, 30);
        var workflowFile = Uri.EscapeDataString(_githubOptions.WorkflowFileName);
        using var response = await gitHubApiClient.SendAsync(
            HttpMethod.Get,
            $"{baseUrl}/repos/{owner}/{repository}/actions/workflows/{workflowFile}/runs?per_page={perPage}",
            cancellationToken: cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Workflow may not be configured yet — fall back to all runs.
            response.Dispose();
            using var allRunsResponse = await gitHubApiClient.SendAsync(
                HttpMethod.Get,
                $"{baseUrl}/repos/{owner}/{repository}/actions/runs?per_page={perPage}",
                cancellationToken: cancellationToken);

            await gitHubApiClient.EnsureSuccessAsync(
                allRunsResponse,
                $"list workflow runs for {owner}/{repository}",
                cancellationToken);

            return await ParseWorkflowRunsAsync(allRunsResponse, cancellationToken);
        }

        await gitHubApiClient.EnsureSuccessAsync(
            response,
            $"list workflow runs for {owner}/{repository}",
            cancellationToken);

        return await ParseWorkflowRunsAsync(response, cancellationToken);
    }

    private static async Task<IReadOnlyList<GitHubWorkflowRunSummary>> ParseWorkflowRunsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!document.RootElement.TryGetProperty("workflow_runs", out var runsElement) ||
            runsElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var runs = new List<GitHubWorkflowRunSummary>();
        foreach (var item in runsElement.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idElement) && idElement.TryGetInt64(out var runId)
                ? runId
                : 0L;
            var status = item.TryGetProperty("status", out var statusElement)
                ? statusElement.GetString() ?? "unknown"
                : "unknown";
            var conclusion = item.TryGetProperty("conclusion", out var conclusionElement) &&
                             conclusionElement.ValueKind != JsonValueKind.Null
                ? conclusionElement.GetString()
                : null;
            var name = item.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? "Workflow"
                : "Workflow";
            var branch = item.TryGetProperty("head_branch", out var branchElement)
                ? branchElement.GetString() ?? string.Empty
                : string.Empty;
            var headSha = item.TryGetProperty("head_sha", out var shaElement)
                ? shaElement.GetString() ?? string.Empty
                : string.Empty;
            var title = item.TryGetProperty("display_title", out var titleElement)
                ? titleElement.GetString() ?? string.Empty
                : string.Empty;
            var htmlUrl = item.TryGetProperty("html_url", out var htmlUrlElement)
                ? htmlUrlElement.GetString() ?? string.Empty
                : string.Empty;

            DateTimeOffset? createdAt = null;
            if (item.TryGetProperty("created_at", out var createdElement) &&
                createdElement.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(createdElement.GetString(), out var parsedCreated))
            {
                createdAt = parsedCreated;
            }

            DateTimeOffset? updatedAt = null;
            if (item.TryGetProperty("updated_at", out var updatedElement) &&
                updatedElement.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(updatedElement.GetString(), out var parsedUpdated))
            {
                updatedAt = parsedUpdated;
            }

            runs.Add(new GitHubWorkflowRunSummary
            {
                Id = id,
                Name = name,
                Status = status,
                Conclusion = conclusion,
                Branch = branch,
                HeadSha = headSha,
                DisplayTitle = string.IsNullOrWhiteSpace(title) ? name : title,
                HtmlUrl = htmlUrl,
                CreatedAt = createdAt,
                UpdatedAt = updatedAt
            });
        }

        return runs;
    }

    private static string FirstLine(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Commit";
        }

        var trimmed = message.Trim();
        var newline = trimmed.IndexOfAny(['\r', '\n']);
        return newline < 0 ? trimmed : trimmed[..newline].Trim();
    }
}
