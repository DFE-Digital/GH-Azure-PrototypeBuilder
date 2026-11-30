using System.Text;
using PrototypeManager.Domain;
using PrototypeManager.Infrastructure;

namespace PrototypeManager.Tests;

public sealed class PrototypeJourneyScaffoldTests
{
    [Fact]
    public void ApplyOptions_AddsSelectedPagesRoutesAndDfeLayoutForCombined()
    {
        var files = StarterFiles();

        PrototypeJourneyScaffold.ApplyOptions(
            files,
            "Teacher training",
            PrototypeBranding.Combined,
            [
                PrototypeScaffoldPages.Start,
                PrototypeScaffoldPages.TaskList,
                PrototypeScaffoldPages.Question,
                PrototypeScaffoldPages.CheckAnswers,
                PrototypeScaffoldPages.Completion
            ]);

        Assert.Contains("Teacher training", Encoding.UTF8.GetString(files["app/config.json"]));
        Assert.True(files.ContainsKey("app/views/start.html"));
        Assert.True(files.ContainsKey("app/views/task-list.html"));
        Assert.True(files.ContainsKey("app/views/question.html"));
        Assert.True(files.ContainsKey("app/views/check-answers.html"));
        Assert.True(files.ContainsKey("app/views/confirmation.html"));
        Assert.True(files.ContainsKey("app/views/layouts/dfe.html"));
        Assert.Contains("layouts/main.html", Encoding.UTF8.GetString(files["app/views/start.html"]));
        Assert.Contains("layouts/dfe.html", Encoding.UTF8.GetString(files["app/views/question.html"]));
        Assert.Contains("router.post('/question'", Encoding.UTF8.GetString(files["app/routes.js"]));
        Assert.Contains("router.post('/check-answers'", Encoding.UTF8.GetString(files["app/routes.js"]));
        Assert.Contains("/start", Encoding.UTF8.GetString(files["app/views/index.html"]));

        AssertDfeAssetsPresent(files);
        AssertServiceNavigationPresent(files, expectDfeLayout: true);
        Assert.DoesNotContain("{% block header %}", Encoding.UTF8.GetString(files["app/views/start.html"]));
        AssertAppInsightsInstrumentationPresent(files, expectDfeLayout: true);
    }

    [Fact]
    public void ApplyOptions_AddsDfeAssetsAndOmitsGovukHeaderOverrideForDfeStart()
    {
        var files = StarterFiles();

        PrototypeJourneyScaffold.ApplyOptions(
            files,
            "Teacher training",
            PrototypeBranding.Dfe,
            [PrototypeScaffoldPages.Start, PrototypeScaffoldPages.Question]);

        AssertDfeAssetsPresent(files);
        AssertServiceNavigationPresent(files, expectDfeLayout: true);
        Assert.Contains("layouts/dfe.html", Encoding.UTF8.GetString(files["app/views/start.html"]));
        Assert.DoesNotContain("{% block header %}", Encoding.UTF8.GetString(files["app/views/start.html"]));
        Assert.Contains(
            "department-for-education_white.png",
            Encoding.UTF8.GetString(files["app/views/layouts/dfe.html"]));
    }

    [Fact]
    public void ApplyOptions_DoesNotAddDfeAssetsForGovUk()
    {
        var files = StarterFiles();

        PrototypeJourneyScaffold.ApplyOptions(
            files,
            "Teacher training",
            PrototypeBranding.GovUk,
            [PrototypeScaffoldPages.Start, PrototypeScaffoldPages.Question]);

        Assert.False(files.ContainsKey("app/views/layouts/dfe.html"));
        Assert.False(files.ContainsKey("docs/branding.md"));
        Assert.False(files.ContainsKey("app/assets/images/department-for-education_white.png"));
        Assert.False(files.ContainsKey("app/assets/images/department-for-education_black.png"));
        Assert.False(files.ContainsKey("app/assets/sass/settings.scss"));
        Assert.False(files.ContainsKey("app/assets/sass/dfe.scss"));
        Assert.DoesNotContain(
            "department-for-education_black.png",
            Encoding.UTF8.GetString(files["app/assets/sass/application.scss"]));
        Assert.Contains("layouts/main.html", Encoding.UTF8.GetString(files["app/views/start.html"]));
        Assert.DoesNotContain("{% block header %}", Encoding.UTF8.GetString(files["app/views/start.html"]));
        AssertServiceNavigationPresent(files, expectDfeLayout: false);
        AssertAppInsightsInstrumentationPresent(files, expectDfeLayout: false);
    }

    [Fact]
    public void ScaffoldPages_SerializeAndParse_RoundTrips()
    {
        var stored = PrototypeScaffoldPages.Serialize(
        [
            PrototypeScaffoldPages.Start,
            PrototypeScaffoldPages.Completion,
            "not-a-page"
        ]);

        Assert.Equal("start,completion", stored);
        Assert.Equal(
            [PrototypeScaffoldPages.Start, PrototypeScaffoldPages.Completion],
            PrototypeScaffoldPages.Parse(stored));
    }

    [Fact]
    public void IncludesTransactionalJourney_RequiresAllJourneyPages()
    {
        Assert.True(PrototypeScaffoldPages.IncludesTransactionalJourney(
        [
            PrototypeScaffoldPages.TaskList,
            PrototypeScaffoldPages.Question,
            PrototypeScaffoldPages.CheckAnswers,
            PrototypeScaffoldPages.Completion
        ]));

        Assert.False(PrototypeScaffoldPages.IncludesTransactionalJourney(
        [
            PrototypeScaffoldPages.TaskList,
            PrototypeScaffoldPages.Question
        ]));
    }

    private static Dictionary<string, byte[]> StarterFiles() =>
        new(StringComparer.Ordinal)
        {
            ["app/config.json"] = Encoding.UTF8.GetBytes("""{"serviceName":"Service name goes here"}"""),
            ["app/routes.js"] = Encoding.UTF8.GetBytes("const router = {}"),
            ["app/views/index.html"] = Encoding.UTF8.GetBytes("old index"),
            ["app/views/layouts/main.html"] = Encoding.UTF8.GetBytes("{% extends \"govuk-prototype-kit/layouts/govuk-branded.njk\" %}"),
            ["app/assets/sass/application.scss"] = Encoding.UTF8.GetBytes("// starter styles\n")
        };

    private static void AssertServiceNavigationPresent(
        IDictionary<string, byte[]> files,
        bool expectDfeLayout)
    {
        var config = Encoding.UTF8.GetString(files["app/config.json"]);
        Assert.Contains("\"useServiceNavigation\": true", config);
        Assert.Contains("Teacher training", config);

        var mainLayout = Encoding.UTF8.GetString(files["app/views/layouts/main.html"]);
        Assert.Contains("govukServiceNavigation", mainLayout);
        Assert.Contains("serviceName: serviceName", mainLayout);
        Assert.Contains("design-system.service.gov.uk/components/service-navigation", mainLayout);

        if (expectDfeLayout)
        {
            var dfeLayout = Encoding.UTF8.GetString(files["app/views/layouts/dfe.html"]);
            Assert.Contains("govukServiceNavigation", dfeLayout);
            Assert.Contains("serviceName: serviceName", dfeLayout);
        }
    }

    private static void AssertDfeAssetsPresent(IDictionary<string, byte[]> files)
    {
        Assert.True(files.ContainsKey("app/assets/images/department-for-education_white.png"));
        Assert.True(files.ContainsKey("app/assets/images/department-for-education_black.png"));
        Assert.True(files["app/assets/images/department-for-education_white.png"].Length > 0);
        Assert.True(files["app/assets/images/department-for-education_black.png"].Length > 0);

        var settings = Encoding.UTF8.GetString(files["app/assets/sass/settings.scss"]);
        Assert.Contains("https://rsms.me/inter/inter.css", settings);
        Assert.Contains("$govuk-font-family: 'Inter', sans-serif", settings);

        Assert.False(files.ContainsKey("app/assets/sass/dfe.scss"));
        var application = Encoding.UTF8.GetString(files["app/assets/sass/application.scss"]);
        Assert.Contains("// starter styles", application);
        Assert.Contains("department-for-education_black.png", application);
        Assert.Contains(".govuk-header__link .govuk-header__logotype", application);

        var layout = Encoding.UTF8.GetString(files["app/views/layouts/dfe.html"]);
        Assert.Contains("department-for-education_white.png", layout);
        Assert.True(files.ContainsKey("docs/branding.md"));
        Assert.Contains("Inter", Encoding.UTF8.GetString(files["docs/branding.md"]));
        Assert.Contains("application.scss", Encoding.UTF8.GetString(files["docs/branding.md"]));
    }

    private static void AssertAppInsightsInstrumentationPresent(
        IDictionary<string, byte[]> files,
        bool expectDfeLayout)
    {
        Assert.True(files.ContainsKey("app/assets/javascripts/appinsights.js"));
        var loader = Encoding.UTF8.GetString(files["app/assets/javascripts/appinsights.js"]);
        Assert.Contains("/prototype-manager/appinsights-config", loader);
        Assert.Contains("js.monitor.azure.com/scripts/b/ai.3.gbl.min.js", loader);
        Assert.DoesNotContain("InstrumentationKey=", loader);

        var routes = Encoding.UTF8.GetString(files["app/routes.js"]);
        Assert.Contains("prototype-manager/appinsights-config", routes);
        Assert.Contains("process.env.APPLICATIONINSIGHTS_CONNECTION_STRING", routes);
        Assert.DoesNotContain("InstrumentationKey=", routes);

        var mainLayout = Encoding.UTF8.GetString(files["app/views/layouts/main.html"]);
        Assert.Contains("/public/javascripts/appinsights.js", mainLayout);
        Assert.Contains("{{ super() }}", mainLayout);

        if (expectDfeLayout)
        {
            var dfeLayout = Encoding.UTF8.GetString(files["app/views/layouts/dfe.html"]);
            Assert.Contains("/public/javascripts/appinsights.js", dfeLayout);
            Assert.Contains("{{ super() }}", dfeLayout);
        }

        foreach (var content in files.Values.Select(Encoding.UTF8.GetString))
        {
            Assert.DoesNotContain("InstrumentationKey=", content);
        }
    }
}
