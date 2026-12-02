// App Service (Linux) in the existing plan. Serves API and web app.

param name string
param location string
param tags object
param linuxFxVersion string
param appServicePlanId string

@description('Resource ID of the application\'s user-assigned identity.')
param identityId string

@description('Client ID of that identity; the application uses it to sign in to database, storage and e-mail.')
param identityClientId string

param appInsightsConnectionString string
param sqlServerFqdn string
param databaseName string
param blobEndpoint string
param emailEndpoint string
param emailSender string

@description('E-mail address of the first administrator; the account is created at startup if missing.')
param initialAdminEmail string

@description('Endpoint of the Belegerkennung; empty: the feature is off and the Belegprüfung says so.')
param belegerkennungEndpoint string = ''

param belegerkennungCompletionModel string = ''
param belegerkennungCompletionDeployment string = ''
param belegerkennungEmbeddingModel string = ''
param belegerkennungEmbeddingDeployment string = ''

@description('Azure OpenAI endpoint of the resource of the Belegerkennung, for the Assistent; empty: the Assistent says it is not set up.')
param assistentEndpoint string = ''

// Read by the application (section Belegerkennung). The analyzer ID and its schema ship with the application.
var belegerkennungSettings = empty(belegerkennungEndpoint)
  ? []
  : [
      {
        name: 'Belegerkennung__Enabled'
        value: 'true'
      }
      {
        name: 'Belegerkennung__Endpoint'
        value: belegerkennungEndpoint
      }
      {
        // The EU data zone; the model deployments are Data Zone Standard as well.
        name: 'Belegerkennung__ProcessingLocation'
        value: 'dataZone'
      }
      {
        name: 'Belegerkennung__CompletionModel'
        value: belegerkennungCompletionModel
      }
      {
        name: 'Belegerkennung__CompletionDeployment'
        value: belegerkennungCompletionDeployment
      }
      {
        name: 'Belegerkennung__EmbeddingModel'
        value: belegerkennungEmbeddingModel
      }
      {
        name: 'Belegerkennung__EmbeddingDeployment'
        value: belegerkennungEmbeddingDeployment
      }
      // The Assistent uses the chat deployment of the same resource over Azure OpenAI (v1 API); same role, no new resource.
      {
        name: 'Assistent__Enabled'
        value: 'true'
      }
      {
        name: 'Assistent__Endpoint'
        value: assistentEndpoint
      }
      {
        name: 'Assistent__Deployment'
        value: belegerkennungCompletionDeployment
      }
    ]

var databaseConnectionString = 'Server=tcp:${sqlServerFqdn},1433;Database=${databaseName};Authentication=Active Directory Managed Identity;User Id=${identityClientId};Encrypt=True;TrustServerCertificate=False;Connection Timeout=60;'

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: name
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identityId}': {}
    }
  }
  properties: {
    serverFarmId: appServicePlanId
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: {
      linuxFxVersion: linuxFxVersion
      alwaysOn: true
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      healthCheckPath: '/api/health'
      appSettings: concat([
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: appInsightsConnectionString
        }
        {
          // Lets DefaultAzureCredential pick the right identity.
          name: 'AZURE_CLIENT_ID'
          value: identityClientId
        }
        {
          // The App Service front end terminates TLS; this makes the application see the
          // original scheme and client address (secure cookies, rate limiting per address).
          name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED'
          value: 'true'
        }
        {
          name: 'App__Mode'
          value: 'Normal'
        }
        {
          // Used in links sent by e-mail; never derived from request headers in production.
          name: 'App__PublicUrl'
          value: 'https://${name}.azurewebsites.net'
        }
        {
          name: 'App__InitialAdminEmail'
          value: initialAdminEmail
        }
        {
          name: 'ConnectionStrings__Database'
          value: databaseConnectionString
        }
        {
          name: 'Storage__BlobEndpoint'
          value: blobEndpoint
        }
        {
          name: 'Email__Endpoint'
          value: emailEndpoint
        }
        {
          name: 'Email__Sender'
          value: emailSender
        }
        {
          name: 'TZ'
          value: 'Europe/Vienna'
        }
      ], belegerkennungSettings)
    }
  }
}

// Keeps the application's console output (its log) on the App Service file system.
// Without it only startup messages survive and a failure at run time leaves no trace.
resource containerLogs 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: app
  name: 'logs'
  properties: {
    httpLogs: {
      fileSystem: {
        enabled: true
        retentionInDays: 7
        retentionInMb: 100
      }
    }
  }
}

// Publishing happens only through the workflow's Entra sign-in,
// never with user name and password.
resource noFtpCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: app
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource noScmCredentials 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: app
  name: 'scm'
  properties: {
    allow: false
  }
}

output id string = app.id
output name string = app.name
output url string = 'https://${app.properties.defaultHostName}'
