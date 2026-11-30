using PrototypeManager.Domain;
using PrototypeManager.Infrastructure;

namespace PrototypeManager.Tests;

public sealed class PrototypeAppServiceQuotaServiceTests
{
    [Fact]
    public async Task MockService_ReturnsFreeTierQuotas_ForLivePrototype()
    {
        var service = new MockPrototypeAppServiceQuotaService();
        var report = await service.GetReportAsync(new Prototype
        {
            Name = "Quota prototype",
            Slug = "quota-prototype",
            Status = PrototypeStatus.Live,
            AzureWebAppName = "s186d01-pt-app-quota",
            Sku = "F1"
        });

        Assert.True(report.Available);
        Assert.True(report.IsFreeTier);
        Assert.Contains(report.Items, item => item.Key == "CpuTime" && item.Name == "CPU time (Day)");
        Assert.Contains(report.Items, item => item.Key == "CpuTimeMinute");
        Assert.Contains(report.Items, item => item.Key == "MemoryWorkingSet");
        Assert.Contains(report.Items, item => item.Key == "BytesSent");
        Assert.Contains(report.Items, item => item.Key == "FailedRequestsStartingSite");
        // Failed app starts has no reset countdown in Azure; other Free quotas do.
        Assert.All(
            report.Items.Where(item => item.Key != "FailedRequestsStartingSite"),
            item => Assert.False(string.IsNullOrWhiteSpace(item.ResetDisplay)));
        Assert.Contains(
            report.Items,
            item => item.Key == "FailedRequestsStartingSite" && string.IsNullOrWhiteSpace(item.ResetDisplay));
    }

    [Fact]
    public async Task MockService_ReturnsUnavailable_WhenNotLive()
    {
        var service = new MockPrototypeAppServiceQuotaService();
        var report = await service.GetReportAsync(new Prototype
        {
            Name = "Pending prototype",
            Slug = "pending-prototype",
            Status = PrototypeStatus.Provisioning,
            AzureWebAppName = "s186d01-pt-app-pending"
        });

        Assert.False(report.Available);
        Assert.Contains("live", report.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }
}
