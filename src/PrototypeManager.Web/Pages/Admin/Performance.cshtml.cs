using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PrototypeManager.Application;

namespace PrototypeManager.Web.Pages.Admin;

public sealed class PerformanceModel(IPrototypePerformanceInsightsService performanceInsightsService) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? PrototypeId { get; set; }

    public PrototypePerformanceReport Report { get; private set; } = new();

    public async Task OnGetAsync()
    {
        Report = await performanceInsightsService.GetReportAsync(PrototypeId);
        PrototypeId = Report.SelectedPrototypeId;
    }
}
