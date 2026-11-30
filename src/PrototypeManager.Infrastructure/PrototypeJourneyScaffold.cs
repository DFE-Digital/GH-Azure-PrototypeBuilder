using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal static class PrototypeJourneyScaffold
{
    public static void ApplyOptions(
        IDictionary<string, byte[]> files,
        string serviceName,
        string branding,
        IReadOnlyList<string> pages)
    {
        var normalisedBranding = PrototypeBranding.Normalise(branding);
        var selectedPages = pages
            .Where(PrototypeScaffoldPages.IsValid)
            .Select(page => page.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        UpdateConfig(files, serviceName);
        EnsureMainLayout(files);
        EnsureDfeLayout(files, normalisedBranding);

        var startHref = ResolveStartHref(selectedPages);

        foreach (var page in selectedPages)
        {
            AddPage(files, page, normalisedBranding, startHref);
        }

        if (selectedPages.Length > 0)
        {
            UpdateIndex(files, selectedPages, normalisedBranding);
            UpdateRoutes(files, selectedPages);
        }

        EnsureAppInsightsInstrumentation(files);
    }

    private static string ResolveStartHref(IReadOnlyList<string> pages)
    {
        if (pages.Contains(PrototypeScaffoldPages.TaskList, StringComparer.OrdinalIgnoreCase))
        {
            return "/task-list";
        }

        if (pages.Contains(PrototypeScaffoldPages.Question, StringComparer.OrdinalIgnoreCase))
        {
            return "/question";
        }

        if (pages.Contains(PrototypeScaffoldPages.CheckAnswers, StringComparer.OrdinalIgnoreCase))
        {
            return "/check-answers";
        }

        if (pages.Contains(PrototypeScaffoldPages.Completion, StringComparer.OrdinalIgnoreCase))
        {
            return "/confirmation";
        }

        return "/";
    }

    private static void UpdateConfig(IDictionary<string, byte[]> files, string serviceName)
    {
        const string path = "app/config.json";
        JsonObject config;
        if (files.TryGetValue(path, out var existing))
        {
            config = JsonNode.Parse(Encoding.UTF8.GetString(existing)) as JsonObject ?? new JsonObject();
        }
        else
        {
            config = new JsonObject();
        }

        if (!string.IsNullOrWhiteSpace(serviceName))
        {
            config["serviceName"] = serviceName;
        }

        config["useServiceNavigation"] = true;
        if (config["plugins"] is not JsonObject)
        {
            config["plugins"] = new JsonObject
            {
                ["govuk-frontend"] = new JsonObject { ["rebrand"] = true }
            };
        }

        files[path] = Encoding.UTF8.GetBytes(
            config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private static void EnsureMainLayout(IDictionary<string, byte[]> files)
    {
        // Keep the kit base layout, but always render Service navigation with the service name.
        // https://design-system.service.gov.uk/components/service-navigation/
        files["app/views/layouts/main.html"] = Encoding.UTF8.GetBytes(MainLayout);
    }

    private static void EnsureDfeLayout(IDictionary<string, byte[]> files, string branding)
    {
        if (branding is not (PrototypeBranding.Dfe or PrototypeBranding.Combined))
        {
            return;
        }

        files["app/views/layouts/dfe.html"] = Encoding.UTF8.GetBytes(DfeLayout);
        files["docs/branding.md"] = Encoding.UTF8.GetBytes(BrandingNotes);
        files["app/assets/images/department-for-education_white.png"] =
            KitAssets.Read("images/department-for-education_white.png");
        files["app/assets/images/department-for-education_black.png"] =
            KitAssets.Read("images/department-for-education_black.png");
        files["app/assets/sass/settings.scss"] = Encoding.UTF8.GetBytes(DfeSettingsScss);
        EnsureDfeApplicationStyles(files);
    }

    private static void EnsureDfeApplicationStyles(IDictionary<string, byte[]> files)
    {
        const string path = "app/assets/sass/application.scss";
        var existing = files.TryGetValue(path, out var bytes)
            ? Encoding.UTF8.GetString(bytes)
            : string.Empty;

        if (existing.Contains("department-for-education_black.png", StringComparison.Ordinal))
        {
            return;
        }

        var separator = existing.Length == 0 || existing.EndsWith('\n') ? string.Empty : "\n";
        files[path] = Encoding.UTF8.GetBytes(existing + separator + DfeBrandingScss);
    }

    private static void AddPage(
        IDictionary<string, byte[]> files,
        string page,
        string branding,
        string startHref)
    {
        var layout = ResolveLayout(page, branding);
        files[$"app/views/{ViewPath(page)}"] = Encoding.UTF8.GetBytes(RenderPage(page, layout, startHref));
    }

    private static string ResolveLayout(string page, string branding) =>
        branding switch
        {
            PrototypeBranding.Dfe => "layouts/dfe.html",
            PrototypeBranding.Combined when !string.Equals(page, PrototypeScaffoldPages.Start, StringComparison.OrdinalIgnoreCase)
                => "layouts/dfe.html",
            _ => "layouts/main.html"
        };

    private static string ViewPath(string page) => page switch
    {
        PrototypeScaffoldPages.Completion => "confirmation.html",
        _ => $"{page}.html"
    };

    private static string RoutePath(string page) => page switch
    {
        PrototypeScaffoldPages.Completion => "/confirmation",
        _ => $"/{page}"
    };

    private static void UpdateIndex(
        IDictionary<string, byte[]> files,
        IReadOnlyList<string> pages,
        string branding)
    {
        var first = pages.Contains(PrototypeScaffoldPages.Start, StringComparer.OrdinalIgnoreCase)
            ? PrototypeScaffoldPages.Start
            : pages[0];
        // Index itself stays on the default layout unless whole-app DfE branding is selected.
        var indexLayout = branding == PrototypeBranding.Dfe ? "layouts/dfe.html" : "layouts/main.html";
        var journeyHref = RoutePath(first);

        files["app/views/index.html"] = Encoding.UTF8.GetBytes(
            $$$"""
            {% extends "{{{indexLayout}}}" %}

            {% set pageName="Home" %}

            {% block content %}
            <div class="govuk-grid-row">
              <div class="govuk-grid-column-two-thirds">
                <h1 class="govuk-heading-xl">{{ serviceName }}</h1>
                <p class="govuk-body">
                  This prototype was created with Prototype Manager using {{{branding}}} branding.
                </p>
                <p class="govuk-body">
                  <a class="govuk-link" href="{{{journeyHref}}}">Open the scaffolded journey</a>
                </p>
                <p class="govuk-body">
                  Edit pages under <code>app/views</code> and routes in <code>app/routes.js</code>.
                </p>
              </div>
            </div>
            {% endblock %}

            """);
    }

    private static void UpdateRoutes(IDictionary<string, byte[]> files, IReadOnlyList<string> pages)
    {
        var builder = new StringBuilder();
        builder.AppendLine("//");
        builder.AppendLine("// For guidance on how to create routes see:");
        builder.AppendLine("// https://prototype-kit.service.gov.uk/docs/create-routes");
        builder.AppendLine("//");
        builder.AppendLine();
        builder.AppendLine("const govukPrototypeKit = require('govuk-prototype-kit')");
        builder.AppendLine("const router = govukPrototypeKit.requests.setupRouter()");
        builder.AppendLine();
        builder.AppendLine("// Journey routes generated by Prototype Manager");

        if (pages.Contains(PrototypeScaffoldPages.Start, StringComparer.OrdinalIgnoreCase) &&
            pages.Contains(PrototypeScaffoldPages.TaskList, StringComparer.OrdinalIgnoreCase))
        {
            // Start page uses a link; no POST needed.
        }
        else if (pages.Contains(PrototypeScaffoldPages.Start, StringComparer.OrdinalIgnoreCase) &&
                 pages.Contains(PrototypeScaffoldPages.Question, StringComparer.OrdinalIgnoreCase))
        {
            // Start page uses a link; no POST needed.
        }

        if (pages.Contains(PrototypeScaffoldPages.Question, StringComparer.OrdinalIgnoreCase))
        {
            var next = pages.Contains(PrototypeScaffoldPages.CheckAnswers, StringComparer.OrdinalIgnoreCase)
                ? "/check-answers"
                : pages.Contains(PrototypeScaffoldPages.Completion, StringComparer.OrdinalIgnoreCase)
                    ? "/confirmation"
                    : "/";
            builder.AppendLine($"router.post('/question', (req, res) => res.redirect('{next}'))");
        }

        if (pages.Contains(PrototypeScaffoldPages.CheckAnswers, StringComparer.OrdinalIgnoreCase))
        {
            var next = pages.Contains(PrototypeScaffoldPages.Completion, StringComparer.OrdinalIgnoreCase)
                ? "/confirmation"
                : "/";
            builder.AppendLine($"router.post('/check-answers', (req, res) => res.redirect('{next}'))");
        }

        builder.AppendLine();
        builder.AppendLine(AppInsightsConfigRoute.TrimEnd());
        builder.AppendLine();
        builder.AppendLine("module.exports = router");
        builder.AppendLine();

        files["app/routes.js"] = Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static void EnsureAppInsightsInstrumentation(IDictionary<string, byte[]> files)
    {
        files["app/assets/javascripts/appinsights.js"] = Encoding.UTF8.GetBytes(AppInsightsLoaderJs);
        EnsureAppInsightsRoute(files);
        EnsureAppInsightsLayoutScript(files, "app/views/layouts/main.html");
        EnsureAppInsightsLayoutScript(files, "app/views/layouts/dfe.html");
    }

    private static void EnsureAppInsightsRoute(IDictionary<string, byte[]> files)
    {
        const string path = "app/routes.js";
        if (!files.TryGetValue(path, out var existing))
        {
            files[path] = Encoding.UTF8.GetBytes(
                """
                //
                // For guidance on how to create routes see:
                // https://prototype-kit.service.gov.uk/docs/create-routes
                //

                const govukPrototypeKit = require('govuk-prototype-kit')
                const router = govukPrototypeKit.requests.setupRouter()

                """ + AppInsightsConfigRoute + """

                module.exports = router

                """);
            return;
        }

        var content = Encoding.UTF8.GetString(existing);
        if (content.Contains("prototype-manager/appinsights-config", StringComparison.Ordinal))
        {
            return;
        }

        var separator = content.Length == 0 || content.EndsWith('\n') ? string.Empty : "\n";
        files[path] = Encoding.UTF8.GetBytes(content + separator + "\n" + AppInsightsConfigRoute + "\n");
    }

    private static void EnsureAppInsightsLayoutScript(IDictionary<string, byte[]> files, string path)
    {
        if (!files.TryGetValue(path, out var existing))
        {
            return;
        }

        var content = Encoding.UTF8.GetString(existing);
        if (content.Contains("appinsights.js", StringComparison.Ordinal))
        {
            return;
        }

        var separator = content.Length == 0 || content.EndsWith('\n') ? string.Empty : "\n";
        files[path] = Encoding.UTF8.GetBytes(content + separator + AppInsightsPageScriptsBlock);
    }

    private static string RenderPage(string page, string layout, string startHref) =>
        page switch
        {
            PrototypeScaffoldPages.Start => StartPage(layout, startHref),
            PrototypeScaffoldPages.TaskList => TaskListPage(layout),
            PrototypeScaffoldPages.Question => QuestionPage(layout),
            PrototypeScaffoldPages.CheckAnswers => CheckAnswersPage(layout),
            PrototypeScaffoldPages.Completion => ConfirmationPage(layout),
            _ => throw new InvalidOperationException($"Unsupported scaffold page '{page}'.")
        };

    private static string StartPage(string layout, string startHref) =>
        $$$"""
        {% extends "{{{layout}}}" %}

        {% block pageTitle %}
          Start – {{ serviceName }}
        {% endblock %}

        {% block beforeContent %}
          {{ govukBreadcrumbs({
            items: [
              { text: "Home", href: "/" },
              { text: "Service" }
            ]
          }) }}
        {% endblock %}

        {% block content %}
          <div class="govuk-grid-row">
            <div class="govuk-grid-column-two-thirds">
              <h1 class="govuk-heading-xl">{{ serviceName }}</h1>
              <p class="govuk-body">Use this service to:</p>
              <ul class="govuk-list govuk-list--bullet">
                <li>complete an example application</li>
                <li>check your answers</li>
                <li>get a confirmation</li>
              </ul>
              <p class="govuk-body">It takes around 5 minutes.</p>
              {{ govukButton({
                text: "Start now",
                href: "{{{startHref}}}",
                isStartButton: true
              }) }}
            </div>
          </div>
        {% endblock %}

        """;

    private static string TaskListPage(string layout) =>
        $$$"""
        {% extends "{{{layout}}}" %}

        {% block pageTitle %}
          Task list – {{ serviceName }}
        {% endblock %}

        {% block content %}
          <div class="govuk-grid-row">
            <div class="govuk-grid-column-two-thirds">
              <h1 class="govuk-heading-l">{{ serviceName }}</h1>
              <h2 class="govuk-heading-m">Application</h2>
              {% set incompleteStatus = { tag: { text: "Incomplete", classes: "govuk-tag--blue" } } %}
              {{ govukTaskList({
                idPrefix: "application",
                items: [
                  {
                    title: { text: "Your details" },
                    href: "/question",
                    status: incompleteStatus
                  },
                  {
                    title: { text: "Check and submit" },
                    href: "/check-answers",
                    status: incompleteStatus
                  }
                ]
              }) }}
            </div>
          </div>
        {% endblock %}

        """;

    private static string QuestionPage(string layout) =>
        $$$"""
        {% extends "{{{layout}}}" %}

        {% block pageTitle %}
          Question – {{ serviceName }}
        {% endblock %}

        {% block beforeContent %}
          {{ govukBackLink({ text: "Back", href: "javascript:window.history.back()" }) }}
        {% endblock %}

        {% block content %}
          <div class="govuk-grid-row">
            <div class="govuk-grid-column-two-thirds">
              <form class="form" method="post" action="/question">
                {{ govukInput({
                  id: "full-name",
                  name: "fullName",
                  label: {
                    text: "What is your full name?",
                    classes: "govuk-label--l",
                    isPageHeading: true
                  }
                }) }}
                {{ govukButton({ text: "Continue" }) }}
              </form>
            </div>
          </div>
        {% endblock %}

        """;

    private static string CheckAnswersPage(string layout) =>
        $$$"""
        {% extends "{{{layout}}}" %}

        {% block pageTitle %}
          Check your answers – {{ serviceName }}
        {% endblock %}

        {% block beforeContent %}
          {{ govukBackLink({ text: "Back", href: "javascript:window.history.back()" }) }}
        {% endblock %}

        {% block content %}
          <div class="govuk-grid-row">
            <div class="govuk-grid-column-two-thirds">
              <h1 class="govuk-heading-xl">Check your answers before sending your application</h1>
              {{ govukSummaryList({
                rows: [
                  {
                    key: { text: "Full name" },
                    value: { text: data['fullName'] or "Not provided" },
                    actions: {
                      items: [{ href: "/question", text: "Change", visuallyHiddenText: "full name" }]
                    }
                  }
                ]
              }) }}
              <form method="post" action="/check-answers" novalidate>
                {{ govukButton({ text: "Accept and send" }) }}
              </form>
            </div>
          </div>
        {% endblock %}

        """;

    private static string ConfirmationPage(string layout) =>
        $$$"""
        {% extends "{{{layout}}}" %}

        {% block pageTitle %}
          Confirmation – {{ serviceName }}
        {% endblock %}

        {% block content %}
          <div class="govuk-grid-row">
            <div class="govuk-grid-column-two-thirds">
              {{ govukPanel({
                titleText: "Application complete",
                html: "Your reference number<br><strong>HDJ2123F</strong>"
              }) }}
              <p class="govuk-body">We have sent you a confirmation email.</p>
              <h2 class="govuk-heading-m">What happens next</h2>
              <p class="govuk-body">We will contact you if we need more information.</p>
            </div>
          </div>
        {% endblock %}

        """;

    private const string MainLayout =
        """
        {#
          GOV.UK layout with Service navigation showing the service name.
          https://design-system.service.gov.uk/components/service-navigation/
        #}
        {% extends "govuk-prototype-kit/layouts/govuk-branded.njk" %}

        {% from "govuk/components/service-navigation/macro.njk" import govukServiceNavigation %}

        {% block header %}
          {{ govukHeader({
            homepageUrl: "/",
            containerClasses: "govuk-width-container"
          }) }}
          {{ govukServiceNavigation({
            serviceName: serviceName,
            serviceUrl: "/"
          }) }}
        {% endblock %}

        {# Avoid a second Service navigation when GOV.UK Frontend >= 6 renders this block. #}
        {% block govukServiceNavigation %}{% endblock %}

        """;

    private const string DfeLayout =
        """
        {#
          DfE Header (Rebrand) layout with Service navigation for the service name.
          Guidance: https://design.education.gov.uk/design-system/govuk-rebrand/dfe-header-rebrand
          Service navigation: https://design-system.service.gov.uk/components/service-navigation/
        #}
        {% extends "govuk-prototype-kit/layouts/govuk-branded.njk" %}

        {% from "govuk/components/service-navigation/macro.njk" import govukServiceNavigation %}

        {% block header %}
        <header class="govuk-header" data-module="govuk-header">
          <div class="govuk-header__container govuk-width-container">
            <div class="govuk-header__logo">
              <a href="/" class="govuk-header__link govuk-header__link--homepage">
                <img src="/public/images/department-for-education_white.png" alt="Department for Education" class="govuk-header__logotype">
              </a>
            </div>
          </div>
        </header>
        {{ govukServiceNavigation({
          serviceName: serviceName,
          serviceUrl: "/"
        }) }}
        {% endblock %}

        {# Avoid a second Service navigation when GOV.UK Frontend >= 6 renders this block. #}
        {% block govukServiceNavigation %}{% endblock %}

        """;

    private const string DfeSettingsScss =
        """
        @import url('https://rsms.me/inter/inter.css');
        $govuk-font-family: 'Inter', sans-serif;

        """;

    private const string DfeBrandingScss =
        """
        .govuk-header__link .govuk-header__logotype {
          height: 30px;
        }

        .govuk-header__link:focus .govuk-header__logotype {
          content: url(/public/images/department-for-education_black.png);
          height: 30px;
        }

        """;

    private const string BrandingNotes =
        """
        # Branding

        This prototype was scaffolded with DfE or Combined branding.

        - **GOV.UK** pages use `app/views/layouts/main.html`
        - **DfE** pages use `app/views/layouts/dfe.html` (DfE Header rebrand pattern with landscape logos)
        - **Combined** keeps the start page on GOV.UK branding and uses the DfE layout for pages inside the service
        - Both layouts include [Service navigation](https://design-system.service.gov.uk/components/service-navigation/) with the `serviceName` from `app/config.json`

        Assets included for DfE/Combined:

        - Logos at `app/assets/images/department-for-education_white.png` and `department-for-education_black.png` (served as `/public/images/...`)
        - Inter typeface via `app/assets/sass/settings.scss` (`$govuk-font-family`)
        - Logo sizing / focus swap styles appended to `app/assets/sass/application.scss`

        See the DfE design system guide:
        https://design.education.gov.uk/design-system/govuk-rebrand/dfe-header-rebrand

        """;

    private const string AppInsightsConfigRoute =
        """
        router.get('/prototype-manager/appinsights-config', (req, res) => {
          res.json({ connectionString: process.env.APPLICATIONINSIGHTS_CONNECTION_STRING || '' })
        })
        """;

    private const string AppInsightsPageScriptsBlock =
        """

        {% block pageScripts %}
          {{ super() }}
          <script src="/public/javascripts/appinsights.js" defer></script>
        {% endblock %}

        """;

    private const string AppInsightsLoaderJs =
        """
        (function () {
          fetch('/prototype-manager/appinsights-config')
            .then(function (response) { return response.json() })
            .then(function (config) {
              if (!config || !config.connectionString) {
                return
              }

              var sdkScript = document.createElement('script')
              sdkScript.src = 'https://js.monitor.azure.com/scripts/b/ai.3.gbl.min.js'
              sdkScript.crossOrigin = 'anonymous'
              sdkScript.onload = function () {
                var appInsights = new Microsoft.ApplicationInsights.ApplicationInsights({
                  config: {
                    connectionString: config.connectionString,
                    enableAutoRouteTracking: true
                  }
                })
                appInsights.loadAppInsights()
                appInsights.trackPageView()
              }
              document.head.appendChild(sdkScript)
            })
            .catch(function () { /* no-op when config is unavailable */ })
        })()

        """;
}
