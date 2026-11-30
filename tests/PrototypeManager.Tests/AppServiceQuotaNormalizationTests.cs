using PrototypeManager.Application;
using PrototypeManager.Infrastructure;

namespace PrototypeManager.Tests;

public sealed class AppServiceQuotaNormalizationTests
{
    [Theory]
    [InlineData("Milliseconds", 0d, 3_600_000d, 0d, 60d)]
    [InlineData("Seconds", 0d, 3600d, 0d, 60d)]
    [InlineData("Minutes", 0d, 60d, 0d, 60d)]
    [InlineData("Millisecond", 30_000d, 180_000d, 0.5d, 3d)]
    public void Normalize_ConvertsCpuToMinutes(
        string unit,
        double current,
        double limit,
        double expectedCurrent,
        double expectedLimit)
    {
        var result = AppServiceQuotaDisplay.Normalize("CpuTime", current, limit, unit);

        Assert.Equal("minutes", result.Unit);
        Assert.Equal(expectedCurrent, result.Current, 3);
        Assert.Equal(expectedLimit, result.Limit, 3);
    }

    [Fact]
    public void Normalize_ConvertsBytesToMiB()
    {
        var result = AppServiceQuotaDisplay.Normalize(
            "MemoryWorkingSet",
            0d,
            1024d * 1024d * 1024d,
            "Bytes");

        Assert.Equal("MiB", result.Unit);
        Assert.Equal(0d, result.Current, 3);
        Assert.Equal(1024d, result.Limit, 3);
    }

    [Fact]
    public void Normalize_InfersMillisecondsFromFreeDayLimit()
    {
        var result = AppServiceQuotaDisplay.Normalize("CpuTime", 0d, 3_600_000d, "WeirdUnit");

        Assert.Equal("minutes", result.Unit);
        Assert.Equal(60d, result.Limit, 3);
    }

    [Fact]
    public void FormatAmount_DoesNotShowNegativeSentinelAsMilliseconds()
    {
        var normalized = AppServiceQuotaDisplay.Normalize("CpuTime", 0d, 3_600_000d, "Milliseconds");
        Assert.Equal("0 (minutes)", AppServiceQuotaDisplay.FormatAmount(normalized.Current, normalized.Unit));
        Assert.Equal("60 (minutes)", AppServiceQuotaDisplay.FormatAmount(normalized.Limit, normalized.Unit));
    }

    [Fact]
    public void NormalizeReset_ClearsSentinelTimestamps()
    {
        Assert.Null(AppServiceQuotaDisplay.NormalizeReset(DateTimeOffset.UnixEpoch));
        Assert.Null(AppServiceQuotaDisplay.NormalizeReset(new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.NotNull(AppServiceQuotaDisplay.NormalizeReset(DateTimeOffset.UtcNow.AddHours(5)));
    }

    [Fact]
    public void NextUtcMidnight_IsStartOfNextUtcDay()
    {
        var now = new DateTimeOffset(2026, 11, 30, 18, 30, 0, TimeSpan.Zero);
        var midnight = AppServiceQuotaDisplay.NextUtcMidnight(now);

        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), midnight);
        Assert.Equal("5:30:00", AppServiceQuotaDisplay.FormatReset(midnight, now));
    }

    [Theory]
    [InlineData(0d, 0d, "prototype-quota-meter__fill--ok")]
    [InlineData(36d, 60d, "prototype-quota-meter__fill--ok")]
    [InlineData(36.1d, 60.2d, "prototype-quota-meter__fill--warning")]
    [InlineData(48d, 80d, "prototype-quota-meter__fill--warning")]
    [InlineData(48.1d, 80.2d, "prototype-quota-meter__fill--danger")]
    [InlineData(60d, 100d, "prototype-quota-meter__fill--danger")]
    public void CpuDayMeter_UsesFixedSixtyMinuteAllowance(double usedMinutes, double expectedPercent, string expectedTone)
    {
        var item = new PrototypeAppServiceQuotaItem
        {
            Key = "CpuTime",
            Name = "CPU time (Day)",
            CurrentValue = usedMinutes,
            Limit = PrototypeAppServiceQuotaItem.FreeCpuDayMinutes,
            Unit = "minutes",
            UsageDisplay = $"{usedMinutes} (minutes)",
            LimitDisplay = "60 (minutes)",
            ResetDisplay = "5:00:00"
        };

        Assert.True(item.IsCpuDay);
        Assert.Equal(expectedPercent, item.CpuDayPercentUsed, 1);
        Assert.Equal(expectedTone, item.CpuDayToneClass);
    }
}
