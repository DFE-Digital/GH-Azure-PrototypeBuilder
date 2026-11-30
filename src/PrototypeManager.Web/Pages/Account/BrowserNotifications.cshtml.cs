using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PrototypeManager.Application;

namespace PrototypeManager.Web.Pages.Account;

public sealed class BrowserNotificationsModel(IBrowserAlertsService browserAlertsService) : PageModel
{
    public BrowserAlertsTokenStatus TokenStatus { get; private set; } = new();

    public string BaseUrl { get; private set; } = string.Empty;

    public string AlertsApiUrl { get; private set; } = string.Empty;

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? CreatedToken { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostCreateTokenAsync()
    {
        CreatedToken = await browserAlertsService.CreateOrRotateTokenAsync(
            User.GetEmail(),
            User.GetDisplayName());
        StatusMessage = "Browser alerts token created. Copy it into the Chrome or Edge extension now — it won’t be shown again.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRevokeTokenAsync()
    {
        await browserAlertsService.RevokeTokenAsync(User.GetEmail());
        CreatedToken = null;
        StatusMessage = "Browser alerts token revoked. The extension will stop receiving alerts until you create a new token.";
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        TokenStatus = await browserAlertsService.GetTokenStatusAsync(User.GetEmail());
        BaseUrl = $"{Request.Scheme}://{Request.Host}";
        AlertsApiUrl = $"{BaseUrl}/api/browser-alerts";
    }
}
