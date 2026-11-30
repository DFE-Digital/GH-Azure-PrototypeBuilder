# Prototype Hosting Bicep

This directory contains the locked-down Azure infrastructure template for Prototype Manager.

## What it creates

In the **prototype resource group** (plan is usually a shared Free pool plan passed in by ID):

- Linux Node.js Web App (HTTPS-only, FTPS disabled)
- Log Analytics workspace (`s186d01-pt-law-…`, derived from the web app name)
- Workspace-based Application Insights (`s186d01-pt-ai-…`)
- Required app settings, including `APPLICATIONINSIGHTS_CONNECTION_STRING`
- Required tags

The App Service Application Insights agent extension is **not** enabled (Node kits use a browser SDK from the scaffold instead).

## Compile to ARM JSON

The ASP.NET Core app deploys a compiled ARM template. It does not call the Azure CLI at runtime.

Compile the Bicep template before running Azure provisioning:

```bash
mkdir -p infra/compiled
az bicep build --file infra/prototype-hosting/main.bicep --outfile infra/compiled/prototype-hosting.json
```

If you prefer the standalone Bicep CLI:

```bash
bicep build infra/prototype-hosting/main.bicep --outfile infra/compiled/prototype-hosting.json
```

## Parameters

- `location`
- `appServicePlanId` — resource ID of the shared Free pool plan (or dedicated escalation plan)
- `webAppName`
- `nodeRuntime` (default `NODE|24-lts`)
- `prototypePassword`
- `tags`

## Cost controls

- Free-tier apps attach to the shared F1 plan pool managed by Prototype Manager
- runtime defaults to `NODE|24-lts`
- resource tags are required for every deployment
- Log Analytics retention defaults to 30 days
