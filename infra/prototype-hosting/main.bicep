@description('Azure region for the prototype hosting resources.')
param location string

@description('Resource ID of an existing Linux App Service plan (shared Free pool or dedicated escalation plan).')
param appServicePlanId string

@description('Name of the prototype web app.')
param webAppName string

@description('Node.js runtime for the hosted prototype.')
param nodeRuntime string = 'NODE|24-lts'

@secure()
@description('Prototype password exposed to the app as an app setting for the MVP.')
param prototypePassword string

@description('Required resource tags.')
param tags object

// Derive compliant sibling names from the web app (s186d01-pt-app-… → -law- / -ai-).
// Explicit LAW avoids Azure creating a policy-blocked ai_*_managed resource group.
var logAnalyticsName = replace(webAppName, '-app-', '-law-')
var appInsightsName = replace(webAppName, '-app-', '-ai-')

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: logAnalyticsName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    features: {
      enableLogAccessUsingOnlyResourcePermissions: true
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
    IngestionMode: 'LogAnalytics'
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

resource webApp 'Microsoft.Web/sites@2023-12-01' = {
  name: webAppName
  location: location
  kind: 'app,linux'
  tags: tags
  properties: {
    serverFarmId: appServicePlanId
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: nodeRuntime
      alwaysOn: false
      ftpsState: 'Disabled'
      appSettings: [
        {
          name: 'NODE_ENV'
          value: 'production'
        }
        {
          name: 'PASSWORD'
          value: prototypePassword
        }
        {
          name: 'SCM_DO_BUILD_DURING_DEPLOYMENT'
          value: 'true'
        }
        {
          name: 'WEBSITE_WEBDEPLOY_USE_SCM'
          value: 'true'
        }
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          // Browser SDK reads this via the kit config route; do not enable the App Service
          // agent extension on Node Linux kits — it can break startup and asset serving.
          value: appInsights.properties.ConnectionString
        }
      ]
    }
  }
}

output webAppName string = webApp.name
output defaultHostname string = webApp.properties.defaultHostName
output appInsightsName string = appInsights.name
output appInsightsId string = appInsights.id
output appInsightsConnectionString string = appInsights.properties.ConnectionString
output logAnalyticsName string = logAnalytics.name
