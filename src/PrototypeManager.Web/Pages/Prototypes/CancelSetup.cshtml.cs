using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PrototypeManager.Application;
using PrototypeManager.Domain;
using PrototypeManager.Web;

namespace PrototypeManager.Web.Pages.Prototypes;

public sealed class CancelSetupModel(
    IPrototypeService prototypeService,
    IProvisioningProgressService provisioningProgressService) : PageModel
{
    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var prototype = await prototypeService.GetAccessibleAsync(id, User.GetEmail(), User.IsAdmin(), User.IsSupport());
        if (prototype is null)
        {
            return NotFound();
        }

        return await RedirectAfterActionAsync(id, prototype);
    }

    public async Task<IActionResult> OnPostAsync(Guid id, [FromForm] string? confirmName)
    {
        var prototype = await prototypeService.GetAccessibleAsync(id, User.GetEmail(), User.IsAdmin(), User.IsSupport());
        if (prototype is null)
        {
            return NotFound();
        }

        if (!PrototypeAccess.CanDeletePrototype(prototype, User.GetEmail(), User.IsAdmin(), User.IsSupport()))
        {
            StatusMessage = "Only the prototype owner or an administrator can cancel setup and clean up.";
            return await RedirectAfterActionAsync(id, prototype);
        }

        if (!string.Equals(confirmName?.Trim(), prototype.Name, StringComparison.Ordinal))
        {
            StatusMessage = "Cancellation was not confirmed. Type the prototype app name exactly to cancel setup.";
            return await RedirectAfterActionAsync(id, prototype);
        }

        try
        {
            await prototypeService.AbandonSetupAsync(id, User.GetEmail());
        }
        catch (ValidationException ex)
        {
            StatusMessage = ex.Message;
            return await RedirectAfterActionAsync(id, prototype);
        }

        StatusMessage = $"{prototype.Name} setup was cancelled. Azure cleanup is queued; GitHub repos are left for manual cleanup.";
        return RedirectToPage("/Prototypes/List");
    }

    private async Task<IActionResult> RedirectAfterActionAsync(Guid id, Prototype prototype)
    {
        var jobs = await prototypeService.GetJobsAsync(id);
        var auditEvents = await prototypeService.GetAuditEventsAsync(id);

        if (provisioningProgressService.ShouldShowProgress(prototype, jobs, auditEvents))
        {
            return RedirectToPage("/Prototypes/Setup", new { id });
        }

        return RedirectToPage("/Prototypes/Details", new { id });
    }
}
