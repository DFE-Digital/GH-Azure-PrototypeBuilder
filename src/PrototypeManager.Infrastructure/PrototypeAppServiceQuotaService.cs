using Azure.ResourceManager.AppService.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrototypeManager.Application;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal sealed class MockPrototypeAppServiceQuotaService : IPrototypeAppServiceQuotaService
{
    public Task<PrototypeAppServiceQuotaReport> GetReportAsync(
        Prototype prototype,
        CancellationToken cancellationToken = default)
    {
        if (prototype.Status != PrototypeStatus.Live ||
            string.IsNullOrWhiteSpace(prototype.AzureWebAppName))
        {
            return Task.FromResult(new PrototypeAppServiceQuotaReport
            {
                Available = false,
                StatusMessage = "Quotas are available after the prototype is live on Azure."
            });
        }

        var now = DateTimeOffset.UtcNow;
        var dayReset = AppServiceQuotaDisplay.NextUtcMidnight(now);
        var shortReset = now.AddMinutes(5);
        var memoryReset = now.AddMinutes(5);

        return Task.FromResult(new PrototypeAppServiceQuotaReport
        {
            Available = true,
            Sku = string.IsNullOrWhiteSpace(prototype.Sku) ? "F1" : prototype.Sku,
            IsFreeTier = true,
            Items =
            [
                CreateItem("CpuTime", "CPU time (Day)", 0, PrototypeAppServiceQuotaItem.FreeCpuDayMinutes, "minutes", dayReset),
                CreateItem("CpuTimeMinute", "CPU time (Short)", 0, 3, "minutes", shortReset),
                CreateItem("MemoryWorkingSet", "Memory", 0, 1024, "MiB", memoryReset),
                CreateItem("BytesSent", "Data out", 0, 329.21, "MiB", dayReset),
                CreateItem(
                    "FailedRequestsStartingSite",
                    "Failed app starts",
                    0,
                    15,
                    string.Empty,
                    nextReset: null,
                    "Counts times the app failed to start before Azure stopped retrying.")
            ]
        });
    }

    private static PrototypeAppServiceQuotaItem CreateItem(
        string key,
        string name,
        double current,
        double limit,
        string unit,
        DateTimeOffset? nextReset,
        string? helpText = null) =>
        new()
        {
            Key = key,
            Name = name,
            CurrentValue = current,
            Limit = limit,
            Unit = unit,
            UsageDisplay = AppServiceQuotaDisplay.FormatAmount(current, unit),
            LimitDisplay = AppServiceQuotaDisplay.FormatAmount(limit, unit),
            ResetDisplay = AppServiceQuotaDisplay.FormatReset(nextReset),
            NextResetOn = nextReset,
            HelpText = helpText
        };
}

internal sealed class AzurePrototypeAppServiceQuotaService(
    AzureWebAppResourceResolver resourceResolver,
    ILogger<AzurePrototypeAppServiceQuotaService> logger) : IPrototypeAppServiceQuotaService
{
    private static readonly string[] PreferredOrder =
    [
        "CpuTime",
        "CpuTimeMinute",
        "MemoryWorkingSet",
        "BytesSent",
        "FailedRequestsStartingSite"
    ];

    public async Task<PrototypeAppServiceQuotaReport> GetReportAsync(
        Prototype prototype,
        CancellationToken cancellationToken = default)
    {
        if (!resourceResolver.IsAzureConfigured(prototype) ||
            prototype.Status != PrototypeStatus.Live ||
            string.IsNullOrWhiteSpace(prototype.AzureWebAppName))
        {
            return new PrototypeAppServiceQuotaReport
            {
                Available = false,
                StatusMessage = "Quotas are available after the prototype is live on Azure."
            };
        }

        try
        {
            var webSite = await resourceResolver.GetWebSiteAsync(prototype, cancellationToken);
            var items = new List<PrototypeAppServiceQuotaItem>();

            await foreach (var usage in webSite.GetUsagesAsync(cancellationToken: cancellationToken))
            {
                var mapped = MapUsage(usage);
                if (mapped is not null)
                {
                    items.Add(mapped);
                }
            }

            // Only show Free/Shared plan quotas that match the Azure portal Quotas blade.
            items = OrderItems(items
                .Where(item => PreferredOrder.Any(key =>
                    key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)))
                .ToList());

            if (items.Count == 0)
            {
                return new PrototypeAppServiceQuotaReport
                {
                    Available = false,
                    Sku = prototype.Sku,
                    IsFreeTier = IsFreeTierSku(prototype.Sku),
                    StatusMessage = IsFreeTierSku(prototype.Sku)
                        ? "Azure did not return Free plan quota usage for this web app."
                        : "Free plan quotas only apply on F1/Shared. This prototype is on a higher plan."
                };
            }

            return new PrototypeAppServiceQuotaReport
            {
                Available = true,
                Sku = prototype.Sku,
                IsFreeTier = IsFreeTierSku(prototype.Sku),
                Items = items
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to read App Service quotas for prototype {PrototypeId} ({WebAppName}).",
                prototype.Id,
                prototype.AzureWebAppName);

            return new PrototypeAppServiceQuotaReport
            {
                Available = false,
                Sku = prototype.Sku,
                IsFreeTier = IsFreeTierSku(prototype.Sku),
                StatusMessage = "Unable to read App Service quotas right now."
            };
        }
    }

    private static PrototypeAppServiceQuotaItem? MapUsage(CsmUsageQuota usage)
    {
        var key = usage.Name?.Value?.Trim() ?? string.Empty;
        var localized = usage.Name?.LocalizedValue?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(localized))
        {
            return null;
        }

        var resolvedKey = ResolveKey(key, localized);
        if (!PreferredOrder.Any(preferred => preferred.Equals(resolvedKey, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var displayName = ResolveDisplayName(resolvedKey, localized, key);
        var unit = usage.Unit?.Trim() ?? string.Empty;
        // Azure uses -1 for “no value / unlimited” on some counters.
        var currentRaw = usage.CurrentValue is null ? 0d : Convert.ToDouble(usage.CurrentValue.Value);
        var limitRaw = usage.Limit is null ? 0d : Convert.ToDouble(usage.Limit.Value);
        var current = currentRaw < 0 ? 0d : currentRaw;
        var limit = limitRaw < 0 ? 0d : limitRaw;
        var (displayCurrent, displayLimit, displayUnit) = AppServiceQuotaDisplay.Normalize(
            resolvedKey,
            current,
            limit,
            unit);

        // Always present Free daily CPU against the known 60-minute allowance,
        // resetting at midnight UTC (Azure Free plan behaviour).
        DateTimeOffset? nextReset;
        if (resolvedKey.Equals("CpuTime", StringComparison.OrdinalIgnoreCase))
        {
            displayLimit = PrototypeAppServiceQuotaItem.FreeCpuDayMinutes;
            displayUnit = "minutes";
            nextReset = AppServiceQuotaDisplay.NextUtcMidnight();
        }
        else
        {
            nextReset = AppServiceQuotaDisplay.NormalizeReset(usage.NextResetOn);
        }

        return new PrototypeAppServiceQuotaItem
        {
            Key = resolvedKey,
            Name = displayName,
            CurrentValue = displayCurrent,
            Limit = displayLimit,
            Unit = displayUnit,
            UsageDisplay = AppServiceQuotaDisplay.FormatAmount(displayCurrent, displayUnit),
            LimitDisplay = limitRaw < 0 && !resolvedKey.Equals("CpuTime", StringComparison.OrdinalIgnoreCase)
                ? "—"
                : AppServiceQuotaDisplay.FormatAmount(displayLimit, displayUnit),
            ResetDisplay = AppServiceQuotaDisplay.FormatReset(nextReset),
            NextResetOn = nextReset,
            HelpText = resolvedKey.Equals("FailedRequestsStartingSite", StringComparison.OrdinalIgnoreCase)
                ? "Counts times the app failed to start before Azure stopped retrying."
                : null
        };
    }

    private static string ResolveKey(string value, string localized)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            if (value.Equals("CpuTime", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("CpuTimeMinute", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("MemoryWorkingSet", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("BytesSent", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("FailedRequestsStartingSite", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        var haystack = $"{value} {localized}";
        if (ContainsAny(haystack, "cpu time (day)", "cpu (day)", "cpu day"))
        {
            return "CpuTime";
        }

        if (ContainsAny(haystack, "cpu time (short)", "cpu (short)", "cpu short", "cpu time (minute)"))
        {
            return "CpuTimeMinute";
        }

        if (ContainsAny(haystack, "failed app start", "failed requests starting"))
        {
            return "FailedRequestsStartingSite";
        }

        if (ContainsAny(haystack, "data out", "bytes sent", "bandwidth"))
        {
            return "BytesSent";
        }

        // Prefer exact memory quota labels; avoid matching unrelated “memory …” metrics.
        if (ContainsAny(haystack, "memory working set") ||
            localized.Equals("Memory", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Memory", StringComparison.OrdinalIgnoreCase))
        {
            return "MemoryWorkingSet";
        }

        return string.IsNullOrWhiteSpace(value) ? localized : value;
    }

    private static string ResolveDisplayName(string key, string localized, string value) =>
        key switch
        {
            "CpuTime" => "CPU time (Day)",
            "CpuTimeMinute" => "CPU time (Short)",
            "MemoryWorkingSet" => "Memory",
            "BytesSent" => "Data out",
            "FailedRequestsStartingSite" => "Failed app starts",
            _ => string.IsNullOrWhiteSpace(localized)
                ? (string.IsNullOrWhiteSpace(value) ? key : value)
                : localized
        };

    private static List<PrototypeAppServiceQuotaItem> OrderItems(List<PrototypeAppServiceQuotaItem> items)
    {
        var preferred = new List<PrototypeAppServiceQuotaItem>();
        foreach (var key in PreferredOrder)
        {
            var match = items.FirstOrDefault(item =>
                item.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                preferred.Add(match);
            }
        }

        preferred.AddRange(items.Where(item =>
            PreferredOrder.All(key => !item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))));

        return preferred;
    }

    private static bool IsFreeTierSku(string? sku) =>
        string.Equals(sku, "F1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sku, "D1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sku, "Free", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sku, "Shared", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(needle => haystack.Contains(needle, StringComparison.OrdinalIgnoreCase));
}

internal sealed class PrototypeAppServiceQuotaService(
    MockPrototypeAppServiceQuotaService mockService,
    AzurePrototypeAppServiceQuotaService azureService,
    IOptions<ProvisioningOptions> provisioningOptions) : IPrototypeAppServiceQuotaService
{
    private readonly ProvisioningOptions _provisioningOptions = provisioningOptions.Value;

    private IPrototypeAppServiceQuotaService Implementation =>
        _provisioningOptions.IsAzureMode ? azureService : mockService;

    public Task<PrototypeAppServiceQuotaReport> GetReportAsync(
        Prototype prototype,
        CancellationToken cancellationToken = default) =>
        Implementation.GetReportAsync(prototype, cancellationToken);
}
