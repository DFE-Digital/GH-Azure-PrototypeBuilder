# Prototype Manager

Prototype Manager is an internal ASP.NET Core app for creating and managing tightly controlled Azure hosting environments for GOV.UK Prototype Kit and DfE Frontend prototypes.

## What the app does

- creates prototype records and queues provisioning jobs
- provisions mock or Azure-backed hosting environments behind an interface
- applies naming conventions, tags, and free-tier cost controls
- shows prototype status, live URL, audit history, and deployment history
- creates or links GitHub repositories and can configure deployment via a GitHub App

## How to run locally

1. Make sure .NET 10 SDK is installed.
2. Copy the example config files and fill in local values:

   ```bash
   cp src/PrototypeManager.Web/appsettings.example.json src/PrototypeManager.Web/appsettings.json
   cp src/PrototypeManager.Web/appsettings.Development.example.json src/PrototypeManager.Web/appsettings.Development.json
   ```

3. From the repository root, run:

   ```bash
   dotnet build PrototypeManager.slnx
   dotnet run --project src/PrototypeManager.Web
   ```

4. Open the local URL shown by ASP.NET Core.

In Development, auth uses the configured development user from `src/PrototypeManager.Web/appsettings.Development.json`, and the local database is SQLite (`Data Source=prototype-manager.db`) so local work does not touch shared Dev data.
Hosted Dev uses Azure SQL via the App Service connection string. The provider is chosen from the connection string (SQLite vs SQL Server).

## How to run tests

From the repository root:

```bash
dotnet test PrototypeManager.slnx
```

Or target the test project only:

```bash
dotnet test tests/PrototypeManager.Tests/PrototypeManager.Tests.csproj
```

Useful options:

```bash
# filter by name
dotnet test PrototypeManager.slnx --filter "FullyQualifiedName~GitHubPrototypeCodebaseAssessor"

# quieter console
dotnet test PrototypeManager.slnx --logger "console;verbosity=minimal"
```

Tests do not need Azure or live GitHub credentials. Integrations that call external APIs are covered with null/fakes or early-return paths in unit tests.

### Local configuration (do not commit secrets)

Only the anonymised example files are committed:

- `src/PrototypeManager.Web/appsettings.example.json`
- `src/PrototypeManager.Web/appsettings.Development.example.json`

These are gitignored and must stay local (or use [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets)):

- `src/PrototypeManager.Web/appsettings.json`
- `src/PrototypeManager.Web/appsettings.Development.json`
- `*.pem` private keys

Never put real subscription IDs, API tokens, Notify keys, GitHub App private keys, or installation IDs into the example files or the README.

## Deploy Development

Pushes to the `dev` branch run [`.github/workflows/deploy-development.yml`](.github/workflows/deploy-development.yml), which tests, publishes, and deploys Prototype Manager to the Development App Service:

https://s186d01-app-prototype-manager-h7bff3fsesaqdkg0.westeurope-01.azurewebsites.net

Azure resource name used by the workflow: `s186d01-app-prototype-manager` (must match `msdeploySite` in the publish profile).

### One-time GitHub setup

1. In the Azure portal, open the Dev web app → **Get publish profile** and download the `.PublishSettings` file.
2. In GitHub: **Settings → Environments → Development** (create it if needed).
3. Add an environment secret named `AZURE_WEBAPP_PUBLISH_PROFILE_DEV` whose value is the full contents of that publish profile file.
4. Push to `dev` or run **Actions → Deploy Development → Run workflow**.

### Azure app settings (Dev)

Do not put live connection strings or API keys in git. Configure them on the App Service, for example:

- Connection strings blade: `PrototypeManager` (SQLAzure) for `prototype-manager-dev`
- `ASPNETCORE_ENVIRONMENT` — `Production` for hosted Dev (keeps local Development auth off)
- `AzureAd__TenantId`, `AzureAd__ClientId`, `AzureAd__ClientSecret`, `AzureAd__Instance`, `AzureAd__CallbackPath`
- Plus GitHub, Compass, Notify, and provisioning settings as needed

### Managed identity (required for Azure provisioning)

Locally, `DefaultAzureCredential` uses your Azure CLI / Visual Studio login. On App Service it must use a managed identity.

1. Enable a **system-assigned** managed identity on `s186d01-app-prototype-manager` (Identity blade, or `az webapp identity assign`).
2. Ask a subscription Owner / User Access Administrator to grant that identity **Contributor** on subscription `76c4c747-87a5-47c6-97f3-7248276192f1` (needed so the app can create prototype resource groups and manage the Free plan pool).

Example (run by someone with role-assignment rights):

```bash
PRINCIPAL_ID=$(az webapp identity show \
  --name s186d01-app-prototype-manager \
  --resource-group s186d01-rg-prototype-manager \
  --query principalId -o tsv)

az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role Contributor \
  --scope /subscriptions/76c4c747-87a5-47c6-97f3-7248276192f1
```

After the role assignment propagates (often a few minutes), open **Admin → Azure** and confirm authentication succeeds and the Free plan pool resource group is readable.

### Microsoft Entra ID

The app authenticates DfE work accounts with Microsoft.Identity.Web whenever `DevelopmentUser:Enabled` is `false` (hosted and local). The header shows the signed-in Entra profile name; on first sign-in that profile is stored against the pre-provisioned access record.

1. Register a **Web** app in Entra ID.
2. Add redirect URIs:
   - `https://<your-app>.azurewebsites.net/signin-oidc`
   - `https://<your-app>.azurewebsites.net/signout-callback-oidc`
   - for local Entra: `https://localhost:7091/signin-oidc` and `http://localhost:5628/signin-oidc` (plus matching sign-out callback paths)
3. Enable **ID tokens** under Authentication.
4. Create a client secret; store it only in App Service settings (`AzureAd__ClientSecret`).
5. Set `AzureAd__TenantId` to the DfE tenant (not `common`) so only organisational accounts can sign in.
6. Grant admin consent for Microsoft Graph `User.Read` if prompted.

Set `DevelopmentUser:Enabled` to `true` only for offline local work without Entra.

When Test and Production App Services exist, use the same pattern with distinct secrets (`AZURE_WEBAPP_PUBLISH_PROFILE_TEST`, `AZURE_WEBAPP_PUBLISH_PROFILE_PROD`) on the `Test` / `Production` GitHub environments and matching deploy workflows for the `test` / `production` branches.

## Mock provisioning

- `Provisioning:Mode` defaults to `Mock` in examples until you opt into Azure
- the worker creates Azure-safe names and a fake Azure Websites URL
- passwords are kept in an in-memory job secret store for the MVP
- no real Azure resources are created in mock mode

## Azure provisioning

Set `Provisioning:Mode` to `Azure` and configure:

- `Provisioning:AzureSubscriptionId`
- `Provisioning:Location`
- `Provisioning:CompiledTemplatePath`
- Azure credentials via managed identity or local developer credentials supported by `DefaultAzureCredential`

The runtime app deploys a compiled ARM template using the Azure Resource Manager SDK.

## Required configuration

- `ConnectionStrings:PrototypeManager`
- `Provisioning:*`
- `CostControl:*`
- `AzureAd:*` for Microsoft Entra ID work/school sign-in
- `DevelopmentUser:*` optional local bypass when Entra is not available (`Enabled: false` by default)
- `GitHub:AppId`, `GitHub:InstallationId`, and `GitHub:PrivateKey` (or `PrivateKeyPath`) for GitHub App automation
- `CompassApi:BaseUrl` and `CompassApi:ApiToken` to link prototypes to COMPASS work items and products
- `Notify:ApiKey` and `Notify:PrototypeReadyTemplateId` for GOV.UK Notify emails when a prototype becomes ready

## GitHub App authentication

Prototype Manager uses a GitHub App (installed on the organisation) to create repositories, commit workflows, and manage Actions secrets.

In gitignored `appsettings.json` / `appsettings.Development.json`, or user secrets:

```json
"GitHub": {
  "AppId": 0,
  "InstallationId": 0,
  "PrivateKey": "",
  "PrivateKeyPath": "../../docs/<your-github-app>.private-key.pem"
}
```

Prefer `PrivateKeyPath` pointing at a local `.pem` file (gitignored via `*.pem`) instead of embedding the key in JSON.

`PersonalAccessToken` remains supported only as a fallback.

## GOV.UK Notify

When Azure hosting finishes creating a prototype, Prototype Manager emails the owner via [GOV.UK Notify](https://docs.notifications.service.gov.uk/net.html) using a template with `((subject))` and `((body))` personalisation.

Configure in gitignored `appsettings.json` / `appsettings.Development.json`:

```json
"Notify": {
  "ApiKey": "<govuk-notify-api-key>",
  "PrototypeReadyTemplateId": "<notify-template-id>",
  "HelpEmail": "design.ops@education.gov.uk"
}
```

The email includes the prototype URL, password, GitHub clone URL (when available), how to add team contacts, and DesignOps help details. Email failures are logged and do not fail provisioning.

## GOV.UK frontend setup

The web app uses `GovUk.Frontend.AspNetCore` and the GOV.UK page template. Static GOV.UK assets are restored as part of the web project build because `EnableGovUkFrontendSupport` is enabled in `src/PrototypeManager.Web/PrototypeManager.Web.csproj`.

## Compile the Bicep template

Compile the template before using Azure mode locally:

```bash
mkdir -p infra/compiled
az bicep build --file infra/prototype-hosting/main.bicep --outfile infra/compiled/prototype-hosting.json
```

The Development deploy workflow compiles this automatically and publishes it to `infra/compiled/prototype-hosting.json` under the App Service content root. Without that file on the server, Azure mode reports “Hosting template not found”.

## Security notes

- all pages require authentication except health checks
- Development auth is only enabled in Development
- POST actions use Razor Pages anti-forgery protection
- prototype passwords are never stored in the database as plain text
- users cannot choose arbitrary Azure names, regions, SKUs, or app settings
- secrets live only in gitignored local config, user secrets, or the host environment — not in source control

## Cost control notes

- region defaults to `westeurope`
- SKU defaults to `F1`
- Free (F1) App Service plans are shared in a pool (`s186d01-pt-rg-plans` / `s186d01-pt-asp-free-01`…`10`), up to 10 apps per plan and 10 plans per region
- temporary B1/B2 escalations move the web app to a dedicated plan in the prototype resource group, then back to the Free pool
- deleting a prototype removes its resource group only; shared Free pool plans are left for reuse
- required tags are applied by the Azure provisioner
- expiry dates are capped by configuration

## Application Insights and Performance

New Azure-mode prototypes provision monitoring in the **same resource group** as the web app:

- Log Analytics workspace (`s186d01-pt-law-…`)
- workspace-based Application Insights (`s186d01-pt-ai-…`)
- `APPLICATIONINSIGHTS_CONNECTION_STRING` on the web app (protected system setting)

Kit scaffolds load a browser SDK script that reads the connection string at runtime from `/prototype-manager/appinsights-config` (from the app setting — not committed to Git). The App Service Application Insights **agent extension** is not enabled on Node kits (it can break startup). An explicit Log Analytics workspace avoids Azure creating a separate `ai_*_managed` resource group that fails DfE naming policy.

### Where to view usage

| Place | Audience | What it shows |
|-------|----------|----------------|
| Prototype **Overview** sidebar | Owners and people with access | Free plan App Service quotas (CPU, memory, data out, failed starts) |
| Prototype **Insights** tab | Owners and people with access | Full quota table plus last 7 days App Insights: users, sessions, page views, browsers, top pages, failed requests |
| Admin **Performance** (`/Admin/Performance`) | Admins | App Insights metrics with a prototype picker and fleet summary |

Prototype Manager needs **Monitoring Reader** (or equivalent) on the subscription or prototype resource groups to query telemetry. Prototypes created before this change are not backfilled.

## Known MVP limitations

- Azure provisioning expects a compiled ARM template to exist already
- passwords are passed during provisioning, but Key Vault is not implemented yet
- the exception request workflow is modelled but still basic
- expiry reminder emails are not implemented (ready emails via Notify are)
- custom domains, databases, and paid plans are out of scope for the MVP

## Next steps

- add richer owner and deputy owner update flows
- compile the Bicep template automatically in CI
- move provisioning secrets to Key Vault
