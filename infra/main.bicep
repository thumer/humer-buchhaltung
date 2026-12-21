// Humer Buchhaltung – complete infrastructure of one environment.
// Deployed by the "Deploy infrastructure" workflow into the application's resource group.
// There are no passwords and no keys: all access uses managed identities.

targetScope = 'resourceGroup'

@minLength(3)
@maxLength(40)
@description('Environment name. Resource names and the address <name>.azurewebsites.net derive from it.')
param environmentName string = 'humer-buchhaltung'

@description('Region of all resources.')
param location string = resourceGroup().location

@description('Name of the existing App Service plan.')
param appServicePlanName string

@description('Resource group of the existing App Service plan.')
param appServicePlanResourceGroup string

@description('Runtime stack of the App Service (Linux). From .NET 11 on the identifier is "dotnet|<major>"; up to .NET 10 it was "DOTNETCORE|<major.minor>".')
param linuxFxVersion string = 'dotnet|11'

@description('Object (principal) ID of the deployer identity. It becomes the Entra administrator of the SQL server so that the workflow can apply migrations and grants.')
param deployerPrincipalId string

@description('Display name of the deployer identity.')
param deployerName string

@description('Redundancy of the storage account that holds the Belege.')
@allowed(['Standard_LRS', 'Standard_ZRS', 'Standard_GRS'])
param storageSku string = 'Standard_ZRS'

@description('Provision the e-mail service used for password reset and reminders.')
param deployEmail bool = true

@description('E-mail address of the first administrator. Personal data: supplied by the workflow from a repository variable, never written into this repository.')
param initialAdminEmail string = ''

@description('Provision the Belegerkennung (Azure AI Content Understanding). Documents go there only when a person clicks „Erkennen“.')
param deployBelegerkennung bool = true

@description('Region of the Belegerkennung; in the EU Content Understanding runs only in Sweden Central and West Europe.')
@allowed(['swedencentral', 'westeurope'])
param belegerkennungLocation string = 'swedencentral'

@description('Object ID of an Entra user who may run the recognition from a development machine (trial). Empty: nobody but the application.')
param belegerkennungDeveloperPrincipalId string = ''

@description('Cheap chat model deployed next to the chat model of the Belegerkennung (e.g. gpt-6-luna), for the Vorprüfung of the Postfachimport. Empty: no second deployment.')
param assistentGuenstigesModell string = ''

param assistentGuenstigesModellVersion string = '2026-09-22'

@description('Rate limit of the cheap deployment in thousands of tokens per minute.')
param assistentGuenstigeKapazitaet int = 50

@description('List prices of the cheap model for the estimate (euro per million tokens, invariant culture, e.g. 0.11) and their date; empty: the value of appsettings.json applies.')
param assistentGuenstigePreisEingabe string = ''
param assistentGuenstigePreisGecacht string = ''
param assistentGuenstigePreisAusgabe string = ''
param assistentGuenstigePreisStand string = ''

@description('Provision the Postfachimport: Key Vault for client secrets and tokens, and the Postfach settings of the application.')
param deployPostfach bool = false

@description('Client ID of the app registration at Microsoft (no secret). Empty: Microsoft cannot be connected.')
param postfachMicrosoftClientId string = ''

@description('Who may sign in at Microsoft: consumers (personal accounts), common, organizations or a tenant.')
param postfachMicrosoftAuthority string = 'consumers'

@description('OAuth response mode at Microsoft (fragment or query). Empty: the default of the application (fragment).')
@allowed(['', 'fragment', 'query'])
param postfachMicrosoftResponseMode string = ''

@description('Client ID of the OAuth client at Google (no secret). Empty: Gmail cannot be connected.')
param postfachGoogleClientId string = ''

@description('OAuth response mode at Google (fragment or query). Empty: the default of the application (fragment).')
@allowed(['', 'fragment', 'query'])
param postfachGoogleResponseMode string = ''

@description('Object ID of the Entra user who puts the two client secrets of the Postfachimport into the Key Vault. Empty: nobody but the application.')
param postfachVaultAdminPrincipalId string = ''

var compactName = replace(environmentName, '-', '')

// Key Vault names are global, 3–24 characters, letters, digits and single hyphens, ending in a letter or digit;
// without the hyphens of the environment name this holds for every environment name (like the storage account).
var keyVaultName = 'kv-${take(compactName, 21)}'

var tags = {
  application: 'humer-buchhaltung'
  environment: environmentName
}

// The application's own identity. User-assigned so that client ID and database user
// stay stable even when the App Service is recreated.
resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${environmentName}-app'
  location: location
  tags: tags
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: {
    environmentName: environmentName
    location: location
    tags: tags
    appPrincipalId: appIdentity.properties.principalId
  }
}

module storage 'modules/storage.bicep' = {
  name: 'storage'
  params: {
    name: 'st${take(compactName, 22)}'
    location: location
    tags: tags
    sku: storageSku
    appPrincipalId: appIdentity.properties.principalId
  }
}

module database 'modules/database.bicep' = {
  name: 'database'
  params: {
    serverName: 'sql-${environmentName}'
    databaseName: compactName
    location: location
    tags: tags
    adminPrincipalId: deployerPrincipalId
    adminName: deployerName
  }
}

module email 'modules/email.bicep' = if (deployEmail) {
  name: 'email'
  params: {
    environmentName: environmentName
    tags: tags
    appPrincipalId: appIdentity.properties.principalId
    logWorkspaceId: monitoring.outputs.workspaceId
  }
}

module belegerkennung 'modules/belegerkennung.bicep' = if (deployBelegerkennung) {
  name: 'belegerkennung'
  params: {
    environmentName: environmentName
    location: belegerkennungLocation
    tags: tags
    appPrincipalId: appIdentity.properties.principalId
    developerPrincipalIds: empty(belegerkennungDeveloperPrincipalId) ? [] : [belegerkennungDeveloperPrincipalId]
    logWorkspaceId: monitoring.outputs.workspaceId
    cheapModel: assistentGuenstigesModell
    cheapModelVersion: assistentGuenstigesModellVersion
    cheapCapacityThousandTokensPerMinute: assistentGuenstigeKapazitaet
  }
}

module keyVault 'modules/key-vault.bicep' = if (deployPostfach) {
  name: 'key-vault'
  params: {
    name: keyVaultName
    location: location
    tags: tags
    appPrincipalId: appIdentity.properties.principalId
    secretsAdminPrincipalIds: empty(postfachVaultAdminPrincipalId) ? [] : [postfachVaultAdminPrincipalId]
    logWorkspaceId: monitoring.outputs.workspaceId
  }
}

module app'modules/app-service.bicep' = {
  name: 'app-service'
  params: {
    name: environmentName
    location: location
    tags: tags
    linuxFxVersion: linuxFxVersion
    appServicePlanId: resourceId(appServicePlanResourceGroup, 'Microsoft.Web/serverfarms', appServicePlanName)
    identityId: appIdentity.id
    identityClientId: appIdentity.properties.clientId
    appInsightsConnectionString: monitoring.outputs.appInsightsConnectionString
    sqlServerFqdn: database.outputs.serverFqdn
    databaseName: database.outputs.databaseName
    blobEndpoint: storage.outputs.blobEndpoint
    emailEndpoint: deployEmail ? email!.outputs.endpoint : ''
    emailSender: deployEmail ? email!.outputs.sender : ''
    initialAdminEmail: initialAdminEmail
    belegerkennungEndpoint: deployBelegerkennung ? belegerkennung!.outputs.endpoint : ''
    belegerkennungCompletionModel: deployBelegerkennung ? belegerkennung!.outputs.completionModel : ''
    belegerkennungCompletionDeployment: deployBelegerkennung ? belegerkennung!.outputs.completionDeployment : ''
    belegerkennungEmbeddingModel: deployBelegerkennung ? belegerkennung!.outputs.embeddingModel : ''
    belegerkennungEmbeddingDeployment: deployBelegerkennung ? belegerkennung!.outputs.embeddingDeployment : ''
    assistentEndpoint: deployBelegerkennung ? belegerkennung!.outputs.openAiEndpoint : ''
    assistentGuenstigesDeployment: deployBelegerkennung ? belegerkennung!.outputs.cheapDeployment : ''
    assistentGuenstigeEingabeJeMillion: assistentGuenstigePreisEingabe
    assistentGuenstigeGecachteEingabeJeMillion: assistentGuenstigePreisGecacht
    assistentGuenstigeAusgabeJeMillion: assistentGuenstigePreisAusgabe
    assistentGuenstigeStand: assistentGuenstigePreisStand
    postfachKeyVaultUri: deployPostfach ? keyVault!.outputs.uri : ''
    postfachMicrosoftClientId: deployPostfach ? postfachMicrosoftClientId : ''
    postfachMicrosoftAuthority: postfachMicrosoftAuthority
    postfachMicrosoftResponseMode: postfachMicrosoftResponseMode
    postfachGoogleClientId: deployPostfach ? postfachGoogleClientId : ''
    postfachGoogleResponseMode: postfachGoogleResponseMode
  }
}

// The first administrator is also the one who is told when the application is down.
module alerts 'modules/alerts.bicep' = if (!empty(initialAdminEmail)) {
  name: 'alerts'
  params: {
    environmentName: environmentName
    tags: tags
    appId: app.outputs.id
    alertEmail: initialAdminEmail
  }
}

output appName string = app.outputs.name
output appUrl string = app.outputs.url
output sqlServerFqdn string = database.outputs.serverFqdn
output databaseName string = database.outputs.databaseName
output appIdentityName string = appIdentity.name
output appIdentityClientId string = appIdentity.properties.clientId
output storageAccountName string = storage.outputs.name
output belegerkennungEndpoint string = deployBelegerkennung ? belegerkennung!.outputs.endpoint : ''
output postfachKeyVaultName string = deployPostfach ? keyVault!.outputs.name : ''
