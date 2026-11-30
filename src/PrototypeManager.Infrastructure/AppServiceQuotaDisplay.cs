namespace PrototypeManager.Infrastructure;

/// <summary>
/// Converts ARM <c>CsmUsageQuota</c> raw units into the same display units as the Azure portal Quotas blade.
/// </summary>
internal static class AppServiceQuotaDisplay
{
    public static (double Current, double Limit, string Unit) Normalize(
        string key,
        double current,
        double limit,
        string unit)
    {
        if (key is "CpuTime" or "CpuTimeMinute")
        {
            // Portal shows minutes. ARM often returns Seconds or Milliseconds
            // (e.g. day limit 3600s / 3_600_000ms = 60 minutes).
            if (IsUnit(unit, "Millisecond", "Milliseconds", "ms"))
            {
                return (current / 60_000d, limit / 60_000d, "minutes");
            }

            if (IsUnit(unit, "Second", "Seconds", "s"))
            {
                return (current / 60d, limit / 60d, "minutes");
            }

            if (IsUnit(unit, "Minute", "Minutes", "m"))
            {
                return (current, limit, "minutes");
            }

            // Infer from Free-tier limits when unit is missing/unexpected.
            if (limit is 3_600_000 or 180_000)
            {
                return (current / 60_000d, limit / 60_000d, "minutes");
            }

            if (limit is 3600 or 180)
            {
                return (current / 60d, limit / 60d, "minutes");
            }

            return (current, limit, "minutes");
        }

        if (key is "MemoryWorkingSet" or "BytesSent")
        {
            if (IsUnit(unit, "Byte", "Bytes", "B") || string.IsNullOrWhiteSpace(unit))
            {
                const double mib = 1024d * 1024d;
                return (current / mib, limit / mib, "MiB");
            }

            if (IsUnit(unit, "KiB", "KB", "Kilobytes"))
            {
                return (current / 1024d, limit / 1024d, "MiB");
            }

            if (IsUnit(unit, "MiB", "MB", "Megabytes"))
            {
                return (current, limit, "MiB");
            }

            return (current, limit, "MiB");
        }

        return (current, limit, string.Empty);
    }

    public static DateTimeOffset? NormalizeReset(DateTimeOffset? nextReset)
    {
        if (nextReset is null)
        {
            return null;
        }

        if (nextReset.Value.Year < 2000 ||
            nextReset.Value <= DateTimeOffset.UnixEpoch)
        {
            return null;
        }

        return nextReset;
    }

    /// <summary>
    /// Free plan CPU (Day) resets at midnight UTC.
    /// </summary>
    public static DateTimeOffset NextUtcMidnight(DateTimeOffset? now = null)
    {
        var utc = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero).AddDays(1);
    }

    public static string FormatAmount(double value, string unit) =>
        string.IsNullOrWhiteSpace(unit)
            ? FormatNumber(value)
            : $"{FormatNumber(value)} ({unit})";

    public static string FormatReset(DateTimeOffset? nextReset, DateTimeOffset? now = null)
    {
        if (nextReset is null)
        {
            return string.Empty;
        }

        var remaining = nextReset.Value - (now ?? DateTimeOffset.UtcNow);
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        return $"{(int)remaining.TotalHours}:{remaining.Minutes:D2}:{remaining.Seconds:D2}";
    }

    public static string FormatNumber(double value) =>
        Math.Abs(value % 1) < 0.005
            ? ((long)Math.Round(value)).ToString()
            : value.ToString("0.##");

    private static bool IsUnit(string unit, params string[] candidates) =>
        candidates.Any(candidate => unit.Equals(candidate, StringComparison.OrdinalIgnoreCase));
}
