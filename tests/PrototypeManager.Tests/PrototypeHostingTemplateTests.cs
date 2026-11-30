using System.Text.Json;

namespace PrototypeManager.Tests;

public sealed class PrototypeHostingTemplateTests
{
    [Fact]
    public void CompiledTemplate_IncludesAppInsightsAndConnectionStringSetting()
    {
        var path = ResolveTemplatePath();
        Assert.True(File.Exists(path), $"Expected compiled template at {path}");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        Assert.True(root.TryGetProperty("resources", out var resources));
        Assert.Contains(
            resources.EnumerateArray(),
            resource =>
                resource.TryGetProperty("type", out var type) &&
                string.Equals(type.GetString(), "Microsoft.OperationalInsights/workspaces", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            resources.EnumerateArray(),
            resource =>
                resource.TryGetProperty("type", out var type) &&
                string.Equals(type.GetString(), "Microsoft.Insights/components", StringComparison.OrdinalIgnoreCase));

        var appInsights = resources.EnumerateArray().First(resource =>
            resource.TryGetProperty("type", out var type) &&
            string.Equals(type.GetString(), "Microsoft.Insights/components", StringComparison.OrdinalIgnoreCase));
        Assert.True(appInsights.GetProperty("properties").TryGetProperty("WorkspaceResourceId", out _));

        var webApp = resources.EnumerateArray().First(resource =>
            resource.TryGetProperty("type", out var type) &&
            string.Equals(type.GetString(), "Microsoft.Web/sites", StringComparison.OrdinalIgnoreCase));

        var appSettings = webApp
            .GetProperty("properties")
            .GetProperty("siteConfig")
            .GetProperty("appSettings")
            .EnumerateArray()
            .Select(setting => setting.GetProperty("name").GetString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("APPLICATIONINSIGHTS_CONNECTION_STRING", appSettings);
        Assert.DoesNotContain("ApplicationInsightsAgent_EXTENSION_VERSION", appSettings);

        Assert.True(root.TryGetProperty("outputs", out var outputs));
        Assert.True(outputs.TryGetProperty("appInsightsName", out _));
        Assert.True(outputs.TryGetProperty("appInsightsConnectionString", out _));
    }

    private static string ResolveTemplatePath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "infra", "compiled", "prototype-hosting.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "infra",
            "compiled",
            "prototype-hosting.json"));
    }
}
