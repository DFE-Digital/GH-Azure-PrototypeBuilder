using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Monitor.Query;
using Azure.Monitor.Query.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class PrototypePerformanceInsightsService(
    PrototypeManagerDbContext dbContext,
    IOptions<ProvisioningOptions> provisioningOptions,
    ILogger<PrototypePerformanceInsightsService> logger) : IPrototypePerformanceInsightsService
{
    private const int DefaultLookbackDays = 7;

    public async Task<PrototypePerformanceReport> GetReportAsync(
        Guid? prototypeId = null,
        CancellationToken cancellationToken = default)
    {
        var options = provisioningOptions.Value;
        var livePrototypes = await dbContext.Prototypes.AsNoTracking()
            .Where(prototype =>
                prototype.Status == PrototypeStatus.Live &&
                prototype.AzureWebAppName != "" &&
                prototype.AzureResourceGroupName != "")
            .OrderBy(prototype => prototype.Name)
            .Select(prototype => new PrototypePerformanceOption
            {
                Id = prototype.Id,
                Name = prototype.Name,
                WebAppName = prototype.AzureWebAppName
            })
            .ToListAsync(cancellationToken);

        if (!options.IsAzureMode)
        {
            return new PrototypePerformanceReport
            {
                GeneratedAt = DateTimeOffset.UtcNow,
                LookbackDays = DefaultLookbackDays,
                AzureModeEnabled = options.IsAzureMode,
                Prototypes = livePrototypes,
                StatusMessage = "Performance insights require Provisioning:Mode = Azure."
            };
        }

        if (string.IsNullOrWhiteSpace(options.AzureSubscriptionId))
        {
            return new PrototypePerformanceReport
            {
                GeneratedAt = DateTimeOffset.UtcNow,
                LookbackDays = DefaultLookbackDays,
                AzureModeEnabled = options.IsAzureMode,
                Prototypes = livePrototypes,
                StatusMessage = "Configure Provisioning:AzureSubscriptionId to query Application Insights."
            };
        }

        if (livePrototypes.Count == 0)
        {
            return new PrototypePerformanceReport
            {
                GeneratedAt = DateTimeOffset.UtcNow,
                LookbackDays = DefaultLookbackDays,
                AzureModeEnabled = options.IsAzureMode,
                Prototypes = livePrototypes,
                StatusMessage = "No live prototypes with Azure hosting were found."
            };
        }

        var selectedId = prototypeId is Guid id && livePrototypes.Any(item => item.Id == id)
            ? id
            : livePrototypes[0].Id;

        // Admin Performance queries the fleet; prototype Insights only needs the selected app.
        var selectedIds = prototypeId is not null
            ? [selectedId]
            : livePrototypes.Select(item => item.Id).ToList();
        var prototypes = await dbContext.Prototypes.AsNoTracking()
            .Where(prototype => selectedIds.Contains(prototype.Id))
            .ToListAsync(cancellationToken);

        var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ExcludeInteractiveBrowserCredential = true
        });
        var logsClient = new LogsQueryClient(credential);

        var fleet = new List<PrototypePerformanceSnapshot>();
        foreach (var prototype in prototypes.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            fleet.Add(await QueryPrototypeAsync(
                logsClient,
                options.AzureSubscriptionId,
                prototype,
                cancellationToken));
        }

        return new PrototypePerformanceReport
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            LookbackDays = DefaultLookbackDays,
            AzureModeEnabled = options.IsAzureMode,
            Prototypes = livePrototypes,
            SelectedPrototypeId = selectedId,
            FleetSummaries = fleet
                .OrderByDescending(item => item.PageViews)
                .ThenBy(item => item.PrototypeName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Selected = fleet.FirstOrDefault(item => item.PrototypeId == selectedId)
        };
    }

    private async Task<PrototypePerformanceSnapshot> QueryPrototypeAsync(
        LogsQueryClient logsClient,
        string subscriptionId,
        Prototype prototype,
        CancellationToken cancellationToken)
    {
        var appInsightsName = PrototypeResourceNaming.CreateApplicationInsightsName(prototype.AzureWebAppName);
        var resourceId =
            $"/subscriptions/{subscriptionId}/resourceGroups/{prototype.AzureResourceGroupName}/providers/Microsoft.Insights/components/{appInsightsName}";

        var snapshot = new PrototypePerformanceSnapshot
        {
            PrototypeId = prototype.Id,
            PrototypeName = prototype.Name,
            WebAppName = prototype.AzureWebAppName,
            AppInsightsResourceId = resourceId
        };

        try
        {
            var timeRange = new QueryTimeRange(TimeSpan.FromDays(DefaultLookbackDays));
            var resource = new ResourceIdentifier(resourceId);

            var usage = await logsClient.QueryResourceAsync(
                resource,
                """
                pageViews
                | where timestamp > ago(7d)
                | summarize
                    Users = dcount(user_Id),
                    Sessions = dcount(session_Id),
                    PageViews = count()
                """,
                timeRange,
                cancellationToken: cancellationToken);

            ApplyUsage(snapshot, usage.Value);

            var failed = await logsClient.QueryResourceAsync(
                resource,
                """
                requests
                | where timestamp > ago(7d)
                | where success == false
                | summarize FailedRequests = count()
                """,
                timeRange,
                cancellationToken: cancellationToken);

            if (failed.Value.Table.Rows.Count > 0)
            {
                snapshot.FailedRequests = GetInt64(failed.Value.Table, failed.Value.Table.Rows[0], "FailedRequests");
            }

            var browsers = await logsClient.QueryResourceAsync(
                resource,
                """
                pageViews
                | where timestamp > ago(7d)
                | summarize Count = count() by Name = tostring(client_Browser)
                | where isnotempty(Name)
                | top 8 by Count desc
                """,
                timeRange,
                cancellationToken: cancellationToken);

            var topPages = await logsClient.QueryResourceAsync(
                resource,
                """
                pageViews
                | where timestamp > ago(7d)
                | summarize Count = count() by Name = tostring(name)
                | where isnotempty(Name)
                | top 10 by Count desc
                """,
                timeRange,
                cancellationToken: cancellationToken);

            snapshot.AppInsightsAvailable = true;
            snapshot.Browsers = ReadNamedCounts(browsers.Value.Table);
            snapshot.TopPages = ReadNamedCounts(topPages.Value.Table);
            return snapshot;
        }
        catch (RequestFailedException exception) when (exception.Status is 404 or 403 or 401)
        {
            logger.LogInformation(
                exception,
                "Application Insights unavailable for prototype {PrototypeName} ({ResourceId}).",
                prototype.Name,
                resourceId);

            snapshot.AppInsightsAvailable = false;
            snapshot.ErrorMessage = exception.Status == 404
                ? "Application Insights was not found for this prototype. New creates include it automatically."
                : "Prototype Manager needs Monitoring Reader access to query this Application Insights resource.";
            return snapshot;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Failed to query Application Insights for prototype {PrototypeName}.",
                prototype.Name);

            snapshot.AppInsightsAvailable = false;
            snapshot.ErrorMessage = "Unable to query Application Insights for this prototype right now.";
            return snapshot;
        }
    }

    private static void ApplyUsage(PrototypePerformanceSnapshot snapshot, LogsQueryResult result)
    {
        if (result.Table.Rows.Count == 0)
        {
            snapshot.AppInsightsAvailable = true;
            return;
        }

        var row = result.Table.Rows[0];
        snapshot.AppInsightsAvailable = true;
        snapshot.Users = GetInt64(result.Table, row, "Users");
        snapshot.Sessions = GetInt64(result.Table, row, "Sessions");
        snapshot.PageViews = GetInt64(result.Table, row, "PageViews");
    }

    private static IReadOnlyList<NamedCountRow> ReadNamedCounts(LogsTable table)
    {
        var rows = new List<NamedCountRow>();
        foreach (var row in table.Rows)
        {
            var name = GetString(table, row, "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            rows.Add(new NamedCountRow
            {
                Name = name,
                Count = GetInt64(table, row, "Count")
            });
        }

        return rows;
    }

    private static int GetColumnIndex(LogsTable table, string columnName)
    {
        for (var index = 0; index < table.Columns.Count; index++)
        {
            if (string.Equals(table.Columns[index].Name, columnName, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private static long GetInt64(LogsTable table, LogsTableRow row, string columnName)
    {
        var index = GetColumnIndex(table, columnName);
        if (index < 0)
        {
            return 0;
        }

        var value = row[index];
        return value switch
        {
            null => 0,
            long number => number,
            int number => number,
            double number => Convert.ToInt64(number),
            decimal number => Convert.ToInt64(number),
            string text when long.TryParse(text, out var parsed) => parsed,
            _ => Convert.ToInt64(value)
        };
    }

    private static string GetString(LogsTable table, LogsTableRow row, string columnName)
    {
        var index = GetColumnIndex(table, columnName);
        if (index < 0)
        {
            return string.Empty;
        }

        return Convert.ToString(row[index]) ?? string.Empty;
    }
}
