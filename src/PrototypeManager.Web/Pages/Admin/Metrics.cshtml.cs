using Microsoft.AspNetCore.Mvc.RazorPages;
using PrototypeManager.Application;

namespace PrototypeManager.Web.Pages.Admin;

public sealed class MetricsModel(IOperationsMetricsService operationsMetricsService) : PageModel
{
    public OperationsMetricsReport Report { get; private set; } = new()
    {
        CreateDuration = new DurationSummary(),
        ChangeProcessingDuration = new DurationSummary()
    };

    public async Task OnGetAsync()
    {
        Report = await operationsMetricsService.GetReportAsync();
    }

    public static string FormatDuration(TimeSpan? duration)
    {
        if (duration is null)
        {
            return "—";
        }

        var value = duration.Value;
        if (value.TotalHours >= 1)
        {
            return $"{(int)value.TotalHours}h {value.Minutes}m {value.Seconds}s";
        }

        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds}s";
        }

        return $"{Math.Max(0, (int)value.TotalSeconds)}s";
    }
}
