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

@description('Deployment of the cheap chat model next to the chat model; empty: the application uses the chat model for simple decisions as well.')
param assistentGuenstigesDeployment string = ''

// List prices of the cheap model for the estimate in euro per million tokens (invariant culture, e.g. 0.11) and
// their date („Stand“). Each empty one is left out, so the value of appsettings.json applies.
param assistentGuenstigeEingabeJeMillion string = ''
param assistentGuenstigeGecachteEingabeJeMillion string = ''
param assistentGuenstigeAusgabeJeMillion string = ''
param assistentGuenstigeStand string = ''

@description('Address of the Key Vault of the Postfachimport; empty: the Postfachimport is off and the administration says so.')
param postfachKeyVaultUri string = ''

@description('Client ID of the app registration at Microsoft (no secret); empty: Microsoft cannot be connected.')
param postfachMicrosoftClientId string = ''

@description('Who may sign in at Microsoft: consumers, common, organizations or a tenant. Written only together with the client ID.')
param postfachMicrosoftAuthority string = 'consumers'

@description('OAuth response mode at Microsoft (fragment or query); empty: the default of the application (fragment).')
param postfachMicrosoftResponseMode string = ''

@description('Client ID of the OAuth client at Google (no secret); empty: Gmail cannot be connected.')
param postfachGoogleClientId string = ''

@description('OAuth response mode at Google (fragment or query); empty: the default of the application (fragment).')
param postfachGoogleResponseMode string = ''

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

// The cheap stage of the Assistent exists only next to the Assistent itself; each setting only with a value.
var assistentGuenstigSettings = empty(belegerkennungEndpoint) || empty(assistentGuenstigesDeployment)
  ? []
  : filter(
      [
        {
          name: 'Assistent__GuenstigesDeployment'
          value: assistentGuenstigesDeployment
        }
        {
          name: 'Assistent__GuenstigePreise__EingabeJeMillion'
          value: assistentGuenstigeEingabeJeMillion
        }
        {
          name: 'Assistent__GuenstigePreise__GecachteEingabeJeMillion'
          value: assistentGuenstigeGecachteEingabeJeMillion
        }
        {
          name: 'Assistent__GuenstigePreise__AusgabeJeMillion'
          value: assistentGuenstigeAusgabeJeMillion
        }
        {
          name: 'Assistent__GuenstigePreise__Stand'
          value: assistentGuenstigeStand
        }
      ],
      setting => !empty(setting.value)
    )

// Read by the application (section Postfach). Client IDs are no secrets; the client secrets and the tokens lie in
// the Key Vault, which the application reaches with its identity (AZURE_CLIENT_ID). Each optional setting only with a value.
var postfachSettings = empty(postfachKeyVaultUri)
  ? []
  : filter(
      [
        {
          name: 'Postfach__Enabled'
          value: 'true'
        }
        {
          name: 'Postfach__KeyVaultUri'
          value: postfachKeyVaultUri
        }
        {
          name: 'Postfach__Microsoft__ClientId'
          value: postfachMicrosoftClientId
        }
        {
          name: 'Postfach__Microsoft__Authority'
          value: empty(postfachMicrosoftClientId) ? '' : postfachMicrosoftAuthority
        }
        {
          name: 'Postfach__Microsoft__ResponseMode'
          value: empty(postfachMicrosoftClientId) ? '' : postfachMicrosoftResponseMode
        }
        {
          name: 'Postfach__Google__ClientId'
          value: postfachGoogleClientId
        }
        {
          name: 'Postfach__Google__ResponseMode'
          value: empty(postfachGoogleClientId) ? '' : postfachGoogleResponseMode
        }
      ],
      setting => !empty(setting.value)
    )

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
      ], belegerkennungSettings, assistentGuenstigSettings, postfachSettings)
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
