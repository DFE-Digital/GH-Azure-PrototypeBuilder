Build an internal ASP.NET Core web app called **Prototype Manager**.

The app allows DfE users to create and manage hosted GOV.UK Prototype Kit and DfE Frontend prototypes in Azure without giving users direct access to Azure.

Use **Bicep** for Azure infrastructure. Do not use Terraform.

## Product goal

Create a secure internal web app that lets a user:

* create a new prototype hosting environment (scaffold a new GitHub repo or link an existing one)
* connect it to a GitHub repository and configure automated deployment
* provision the approved Azure resources (shared Free App Service plan pool)
* apply cost and safety controls
* see the live prototype URL and Free plan quota usage
* view Application Insights usage for the prototype
* manage owner, deputy owner, contacts and expiry date
* change the prototype password
* cancel stuck setup and clean up Azure resources created for that attempt
* archive or delete the prototype

The app must prevent accidental Azure costs by only allowing approved resource types, approved regions, approved SKUs and required tags.

## Technical stack

Use:

* ASP.NET Core 10
* C#
* Razor Pages or MVC  
* Entity Framework Core
* SQLite for local development
* SQL Server-compatible provider via connection string for hosted environments
* Azure.Identity
* Azure.ResourceManager
* Azure.ResourceManager.Resources
* Azure.ResourceManager.AppService
* Microsoft.Identity.Web for Microsoft Entra ID authentication
* Bicep for infrastructure templates
* background worker service for provisioning jobs
* dependency injection throughout
* xUnit for tests

Create the solution using this structure:

```text
PrototypeManager/
  src/
    PrototypeManager.Web/
    PrototypeManager.Application/
    PrototypeManager.Infrastructure/
    PrototypeManager.Domain/
  tests/
    PrototypeManager.Tests/
  infra/
    prototype-hosting/
      main.bicep
      README.md
  docs/
    decisions/
      0001-use-bicep.md
      0002-avoid-direct-azure-access.md
```

## Core principles

The app must follow these principles:

1. Users do not need Azure portal access.
2. Users cannot choose paid Azure SKUs.
3. Users cannot create arbitrary Azure resources.
4. Every prototype must have an owner, deputy owner and expiry date.
5. Every Azure resource must be tagged.
6. Every prototype must be password protected.
7. The app must keep an audit trail.
8. The app must support a mock provisioning mode for local development.
9. Real Azure provisioning must be behind an interface.
10. The app must be deployable without changing core application code.

## Roles

Implement these roles:

```text
User
- can create prototypes
- can manage prototypes they own
- can view team prototypes

Admin
- can view all prototypes
- can approve exceptions / temporary SKU escalations
- can delete any prototype
- can retry failed provisioning jobs
- can cancel stuck setup and clean up
- can see expired prototypes
- can view Metrics and Performance (Application Insights fleet)
- can manage business area access, admins, dependency health, and GitHub cleanup

Support
- can view all prototypes
- can retry failed provisioning jobs
- can update metadata
- cannot approve paid exceptions
```

For local development, add a simple development user provider that can be configured in `appsettings.Development.json`.

Do not make the development user provider active outside Development environment.

## MVP user journeys

### Create a prototype

A signed-in user can create a prototype by entering:

* prototype name
* service or project name
* team
* directorate
* GitHub repository URL
* owner email
* deputy owner email
* expiry date
* reason for prototype
* confirmation that it contains no real user data
* confirmation that it is not a production service
* prototype password

When the form is submitted:

1. validate the input
2. create a prototype record with status `Requested`
3. create a provisioning job with status `Queued`
4. show a status page

The background worker should then:

1. change prototype status to `Provisioning`
2. when scaffolding: create the GitHub repository and push the kit, then queue hosting create
3. allocate a shared Free App Service plan from the pool
4. create the Azure resource group and deploy the compiled ARM template (web app, Log Analytics, Application Insights)
5. store the generated Azure resource names and set the prototype URL
6. change prototype status to `Live`
7. optionally queue GitHub deployment configuration (publish profile secret, workflow, initial deploy)
8. create audit events for each completed provisioning task

Show progress on a dedicated **Setup** page that polls for task status.

If provisioning fails:

1. set prototype status to `Failed`
2. store the error message
3. create an audit event
4. allow the owner, Admin or Support to retry the failed step
5. allow the owner or Admin to **Cancel setup and clean up** (cancel in-flight jobs, force-delete Azure resources for that attempt, leave GitHub for manual cleanup)

Setup jobs time out after a bounded period; stale Running jobs are reclaimed so cleanup can proceed.

### View prototypes

Create a dashboard showing:

* my prototypes
* team prototypes
* prototypes expiring soon
* failed deployments

Each row should show:

* name
* team
* owner
* status
* live URL
* expiry date
* last deployment status

### Manage a prototype

On the prototype details page, use sections:

* **Overview** — status, business area, live URL, password (when allowed), start/stop when live; sidebar shows Free plan quotas and people with access
* **Access** — owner, deputy owner, and contacts
* **Deploy** — recent commits, GitHub Actions deploy runs, configure/retry deployment, rollback
* **Activity** — audit and job history
* **Insights** — Free plan App Service quotas (full table) plus Application Insights usage for the last 7 days (users, sessions, page views, browsers, top pages, failed requests)
* **Settings** — config vars, archive, delete, retry

Also show:

* prototype name, team / business area
* GitHub repository
* Azure resource group, web app name, SKU
* live URL, status, expiry date

Allow the owner, Admin or Support to:

* change owner, deputy owner and contacts
* extend expiry date
* change password
* retry provisioning / scaffold / GitHub deploy if failed
* cancel stuck setup and clean up (from the Setup page)
* archive prototype
* delete prototype (Azure hosting removed; GitHub repos left for Admin cleanup)

### Free plan quotas

For live Free/Shared apps, read Azure Web App usages and show the same counters as the Azure portal Quotas blade:

* CPU time (Day) — minutes
* CPU time (Short) — minutes
* Memory — MiB
* Data out — MiB
* Failed app starts — count

Normalise ARM units (milliseconds/seconds/bytes) to portal display units. Show a compact summary on Overview and the full table on Insights.

### Application Insights and Admin Performance

New Azure-mode prototypes provision a Log Analytics workspace and workspace-based Application Insights in the **same** resource group as the web app, and set `APPLICATIONINSIGHTS_CONNECTION_STRING`. Kit scaffolds load a browser SDK that reads the connection string at runtime (not committed to Git). The App Service Application Insights agent extension is not enabled for Node kits.

* Prototype **Insights** — per-prototype usage (7 days)
* Admin **Performance** — same metrics with a prototype picker and fleet summary

Prototype Manager needs **Monitoring Reader** (or equivalent) on the subscription or prototype resource groups. Prototypes created before monitoring was added are not backfilled.

### Delete a prototype

Deleting a prototype should:

1. ask for confirmation (type the app name)
2. mark status as `Deleting`
3. create a deletion job
4. delete the Azure resource group when hosting was provisioned (or when force cleanup is set after abandon)
5. mark the prototype as `Deleted`
6. leave GitHub repositories in place for manual / Admin cleanup
7. create an audit event

**Cancel setup and clean up** (Setup page) cancels queued/running setup jobs, sets `ForceAzureCleanup` on the delete job, and removes Azure resources even if Create never finished successfully.

For local development, mock the delete operation.

## Domain model

Create these entities.

### Prototype

Fields:

```csharp
Guid Id
string Name
string Slug
string ServiceName
string Team
string Directorate
string OwnerEmail
string DeputyOwnerEmail
string GitHubRepositoryUrl
string AzureSubscriptionId
string AzureResourceGroupName
string AzureAppServicePlanName
string AzureWebAppName
string PrototypeUrl
PrototypeStatus Status
DateTimeOffset CreatedAt
string CreatedBy
DateTimeOffset ExpiresAt
DateTimeOffset? LastReviewedAt
bool ContainsRealUserData
bool IsProductionService
string Reason
string Region
string Sku
bool ExceptionRequired
```

Statuses:

```csharp
Requested
Queued
Provisioning
Live
Failed
Archived
Deleting
Deleted
Expired
```

### ProvisioningJob

Fields:

```csharp
Guid Id
Guid PrototypeId
ProvisioningJobType Type
ProvisioningJobStatus Status
DateTimeOffset CreatedAt
DateTimeOffset? StartedAt
DateTimeOffset? CompletedAt
int AttemptCount
string? ErrorMessage
string SecretReference
bool ForceAzureCleanup
```

Job types:

```csharp
Create
UpdatePassword
Delete
Retry
ConfigureGitHubDeployment
UpdateAppSettings
ScaffoldGitHubRepository
```

Job statuses:

```csharp
Queued
Running
Succeeded
Failed
Cancelled
```

### AuditEvent

Fields:

```csharp
Guid Id
Guid? PrototypeId
string ActorEmail
string Action
string Details
DateTimeOffset CreatedAt
```

### ExceptionRequest

Fields:

```csharp
Guid Id
Guid PrototypeId
string RequestedBy
string Reason
string RequestedSku
ExceptionRequestStatus Status
string? ApprovedBy
DateTimeOffset? ApprovedAt
DateTimeOffset CreatedAt
```

Statuses:

```csharp
Requested
Approved
Rejected
Cancelled
```

## Application services

Create interfaces in `PrototypeManager.Application`.

```csharp
public interface IPrototypeService
{
    Task<Prototype> CreateAsync(CreatePrototypeRequest request, string actorEmail);
    Task<Prototype?> GetAsync(Guid id);
    Task<IReadOnlyList<Prototype>> GetForUserAsync(string email);
    Task<IReadOnlyList<Prototype>> GetExpiringSoonAsync();
    Task ExtendExpiryAsync(Guid id, DateTimeOffset newExpiryDate, string actorEmail);
    Task ChangePasswordAsync(Guid id, string newPassword, string actorEmail);
    Task ArchiveAsync(Guid id, string actorEmail);
    Task DeleteAsync(Guid id, string actorEmail);
}
```

```csharp
public interface IPrototypeProvisioner
{
    Task<ProvisioningResult> CreatePrototypeAsync(Prototype prototype, string prototypePassword);
    Task<ProvisioningResult> UpdatePasswordAsync(Prototype prototype, string prototypePassword);
    Task DeletePrototypeAsync(Prototype prototype);
}
```

```csharp
public interface ICostControlPolicy
{
    Task ValidateCreateRequestAsync(CreatePrototypeRequest request);
    Task ValidatePrototypeAsync(Prototype prototype);
}
```

```csharp
public interface IAuditService
{
    Task RecordAsync(Guid? prototypeId, string actorEmail, string action, string details);
}
```

Implement two provisioners:

```text
MockPrototypeProvisioner
AzureBicepPrototypeProvisioner
```

Use `MockPrototypeProvisioner` in local development by default.

Use `AzureBicepPrototypeProvisioner` when configuration value `Provisioning:Mode` is set to `Azure`.

## Cost control rules

Implement these rules in `CostControlPolicy`.

Default allowed values:

```json
{
  "AllowedRegions": [ "uksouth" ],
  "AllowedSkus": [ "F1" ],
  "AllowedRuntime": "NODE|24-lts",
  "MaximumExpiryDays": 180,
  "RequireOwner": true,
  "RequireDeputyOwner": true,
  "RequireNoRealUserData": true,
  "RequireNotProduction": true
}
```

Validation rules:

* region must be allowed
* SKU must be F1 unless an exception is approved
* expiry date must be within 180 days unless an exception is approved
* owner email is required
* deputy owner email is required
* GitHub repository URL is required
* prototype must not contain real user data
* prototype must not be a production service
* generated Azure resource names must use the approved naming convention
* tags must include owner, deputy owner, team, expiry date and managedBy

## Azure naming convention

Generate names using a safe slug.

Rules:

* lower case
* letters, numbers and hyphens only
* no spaces
* no underscores
* trim to Azure-safe lengths
* add a short unique suffix

Use the approved DfE-style prefix and patterns (implemented as `s186d01-pt-…`):

```text
Resource group:
s186d01-pt-rg-{prototypeSlug}

Shared Free App Service plan pool (separate plans RG):
s186d01-pt-rg-plans / s186d01-pt-asp-free-01 … 10

Web app:
s186d01-pt-app-{prototypeSlug}

Log Analytics:
s186d01-pt-law-{prototypeSlug}

Application Insights:
s186d01-pt-ai-{prototypeSlug}
```

Free apps attach to a shared F1 plan from the pool (up to 10 apps per plan, up to 10 plans per region). Temporary B1/B2 escalations use a dedicated plan in the prototype resource group, then return to the Free pool.

## Required Azure tags

Apply these tags to every created Azure resource:

```text
purpose=prototype
managedBy=prototype-manager
environment=prototype
team={team}
owner={ownerEmail}
deputyOwner={deputyOwnerEmail}
expiresOn={yyyy-MM-dd}
prototypeId={prototypeId}
prototypeName={prototypeName}
costControl=free-tier
```

## Bicep template

Create `infra/prototype-hosting/main.bicep`.

It must create in the **prototype resource group**:

* Linux Node.js Web App (attached to an existing shared Free plan via `appServicePlanId`)
* Log Analytics workspace
* Workspace-based Application Insights (avoids a separate `ai_*_managed` resource group that fails DfE naming policy)
* app settings including `APPLICATIONINSIGHTS_CONNECTION_STRING`
* HTTPS-only app
* FTPS disabled
* required tags

Do **not** enable the App Service Application Insights agent extension on Node kits (browser SDK is used instead).

Use parameters:

```bicep
param location string
param appServicePlanId string
param webAppName string
param nodeRuntime string = 'NODE|24-lts'
param prototypePassword string
param tags object
```

The Web App must set:

```bicep
httpsOnly: true
```

The Web App site config must set:

```bicep
linuxFxVersion: nodeRuntime
alwaysOn: false
ftpsState: 'Disabled'
```

App settings must include:

```text
NODE_ENV=production
PASSWORD={prototypePassword}
SCM_DO_BUILD_DURING_DEPLOYMENT=true
APPLICATIONINSIGHTS_CONNECTION_STRING={from App Insights}
```

Include a README explaining how to compile the Bicep template to ARM JSON.

The web app must not require the Azure CLI at runtime. Compile the Bicep template as part of build or CI, then deploy the generated ARM JSON from the ASP.NET Core app.

## Azure provisioning implementation

In `AzureBicepPrototypeProvisioner`:

1. authenticate using `DefaultAzureCredential`
2. get the target subscription
3. create or update the resource group
4. deploy the compiled ARM template to the resource group
5. return resource names and prototype URL

Use configuration:

```json
{
  "Provisioning": {
    "Mode": "Mock",
    "AzureSubscriptionId": "",
    "Location": "uksouth",
    "CompiledTemplatePath": "infra/compiled/prototype-hosting.json"
  }
}
```

Do not store prototype passwords in the database as plain text.

For MVP:

* accept the password from the create form
* pass it to the provisioning job
* do not display it again
* for local development, use in-memory job payload storage

For the next iteration:

* store secrets in Azure Key Vault
* pass Key Vault references to App Service settings

## GitHub integration

Use a GitHub App to:

* create or validate repositories in allowed organisations
* scaffold GOV.UK / DfE kit content when creating a new repo
* assign configured collaborators
* write the Azure publish profile as a repository secret
* commit `.github/workflows/deploy-prototype.yml` to the default branch
* trigger the initial deployment when configured

The generated workflow must:

* run on push to `main` and `workflow_dispatch`
* use a concurrency group so only one deploy runs per branch (`cancel-in-progress: true`)
* use Node.js 24
* run `npm install` (kits may not have a lockfile yet)
* run `npm test --if-present`
* deploy to the Azure Web App with the publish profile secret

When configuring deploy for the first time: committing the workflow already triggers `on: push`. Only fall back to `workflow_dispatch` if no recent push-triggered run appears (avoids duplicate deploys racing on the same App Service).

The Deploy section on prototype details shows recent commits and Actions runs, and supports rollback to an earlier commit.

Scaffolded GitHub repositories are **not** auto-deleted when a prototype is deleted; track them for Admin → GitHub cleanup.

## Pages and routes

Create these pages.

```text
GET  /                         Home / getting started
GET  /prototypes               List prototypes
GET  /prototypes/new           Create prototype form (scaffold or host existing)
POST /prototypes/new           Submit create prototype
GET  /prototypes/{id}          Prototype details (section=overview|access|deploy|activity|insights|settings)
GET  /prototypes/setup         Setup progress (polls while provisioning)
POST /prototypes/cancel-setup  Cancel stuck setup and clean up Azure
POST /prototypes/{id}/extend   Extend expiry
POST /prototypes/{id}/password Change password
POST /prototypes/{id}/archive  Archive prototype
POST /prototypes/{id}/delete   Delete prototype
POST /prototypes/{id}/retry    Retry failed hosting provisioning
POST /prototypes/retry-scaffold Retry failed GitHub scaffold
POST /prototypes/configure-github Configure / retry GitHub Actions deploy
GET  /admin                    Admin dashboard
GET  /admin/metrics            Create/change journey metrics
GET  /admin/performance        Application Insights fleet usage
GET  /admin/exceptions         Exception requests
GET  /admin/dependency-health  Azure + GitHub dependency checks
GET  /admin/github-cleanup     Orphaned scaffolded repositories
```

Use DfE / GOV.UK-style plain English content and the existing frontend patterns in the app.

## Forms

### Create prototype form

Fields:

```text
Prototype name
Service or project name
Team
Directorate
GitHub repository URL
Owner email
Deputy owner email
Expiry date
Reason for prototype
Prototype password
Confirmation: this prototype does not contain real user data
Confirmation: this is not a production service
```

Validation:

* all fields required
* expiry date must be in the future
* expiry date must not be more than 180 days away
* owner and deputy owner must be valid email addresses
* GitHub URL must be a valid GitHub repository URL
* both confirmation checkboxes must be checked
* password must be at least 12 characters

## Background jobs

Implement a simple hosted service that polls queued jobs every few seconds.

For MVP, this can run in the same ASP.NET Core app.

Create:

```text
ProvisioningWorker : BackgroundService
```

The worker should:

* find the oldest queued job
* mark it as running
* call `IPrototypeProvisioner`
* update the prototype
* update the job status
* write audit events
* handle errors safely

Do not allow infinite retries.

Maximum attempts: 3.

## Security requirements

* require authentication for all pages except health checks
* restrict admin pages to Admin role
* validate all user input
* never log prototype passwords
* never display prototype passwords after submission
* do not allow users to edit Azure resource names directly
* do not allow users to choose SKUs directly
* do not allow users to choose arbitrary regions
* do not allow users to enter arbitrary app settings
* use anti-forgery tokens on POST actions
* record audit events for create, update, retry, archive and delete actions

## Health checks

Add:

```text
GET /health
GET /health/ready
```

Health checks should report:

* app running
* database reachable
* provisioning mode configured

## Tests

Add tests for:

* slug generation
* cost control validation
* expiry date validation
* create prototype workflow
* failed provisioning workflow
* delete prototype workflow
* audit event creation

## Seed data

In Development environment, seed:

* 2 live prototypes
* 1 failed prototype
* 1 prototype expiring soon
* 1 archived prototype

This makes the dashboard useful during development.

## Acceptance criteria

The product is in a good state when:

1. I can run the app locally.
2. I can create a prototype in mock mode.
3. The app creates a prototype record.
4. The app queues a provisioning job (scaffold and/or create).
5. The background worker processes the job.
6. The prototype moves from `Requested`/`Queued` to `Live`.
7. The app shows a fake Azure URL in mock mode.
8. The prototype list shows my visible prototypes.
9. I can view prototype details including Overview, Access, Deploy, Activity, Insights and Settings.
10. I can extend the expiry date.
11. I can archive a prototype.
12. I can delete a prototype in mock mode.
13. Failed provisioning jobs are visible on Setup and Activity.
14. Owners/admins can retry failed scaffold, hosting, or GitHub deploy steps.
15. Owners/admins can cancel stuck setup and queue forced Azure cleanup.
16. Audit events are recorded.
17. The Bicep/ARM template exists and attaches the web app to a shared Free plan.
18. The template provisions Log Analytics and Application Insights in the prototype resource group.
19. The template sets Node.js runtime, `NODE_ENV=production`, password, and App Insights connection string.
20. The template applies required tags.
21. The app has a clear interface boundary between mock provisioning and real Azure provisioning.
22. The app does not require direct user access to Azure.
23. The app does not allow users to create paid Azure resources without an exception / temporary SKU flow.
24. GitHub App integration can commit the deploy workflow and trigger Actions (with concurrency; no redundant dispatch when push already started).
25. Insights shows Free plan quotas and Application Insights aggregates; Admin Performance shows fleet usage.

## Implementation status

Core MVP and subsequent iterations are largely in place, including:

1. solution/projects, domain, EF Core, Razor Pages UI
2. mock and Azure provisioning worker with scaffold → create → configure GitHub chain
3. shared Free plan pool and temporary SKU escalations
4. GitHub App scaffold, deploy configure, Actions runs UI, rollback
5. Setup progress page with retry and cancel/cleanup
6. Application Insights + Log Analytics in Bicep; Insights tab; Admin Performance
7. Free plan quota display (Overview + Insights)
8. tests and README covering run/config/deploy/security/cost/limitations

## README content

Keep the README current with:

* what the app does
* how to run locally and run tests
* how mock and Azure provisioning work
* required configuration (no secrets in examples)
* how to compile the Bicep template
* Application Insights / Performance / Monitoring Reader
* security notes
* cost control notes (Free pool, escalations)
* known limitations
* next steps

## Known limitations to document

Document these limitations:

* Azure provisioning requires configured managed identity or local Azure credentials (`DefaultAzureCredential` / `az login`)
* prototype password is passed during provisioning but Key Vault is not implemented yet
* exception / temporary higher-plan workflow is basic (B1/B2 escalations exist; review is email-based)
* expiry reminder emails are not implemented yet (ready emails via Notify are)
* Azure Policy is assumed to exist outside the app
* no custom domains
* no databases for prototypes
* Application Insights in Prototype Manager is aggregate-only (no per-user journey / funnel UI yet)
* prototypes created before App Insights provisioning are not backfilled
* GitHub repositories created by scaffolding are not auto-deleted (Admin cleanup list)
* truly hung Azure SDK calls may need process restart until the job timeout / reclaim path can take over
* Monitoring Reader is required for Insights / Performance queries
