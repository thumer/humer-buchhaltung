// Belegerkennung: a Foundry resource (Azure AI Services) for Azure AI Content Understanding, with the
// two model deployments the analyzer of the application uses. No keys: local authentication is off,
// the application signs in with its managed identity. Costs arise only per analysed page and per
// token; neither the resource nor the deployments have a base fee.
//
// The analyzer itself (field schema) ships with the application and is created by it on first use,
// so there is no step in the portal and no data-plane call in the workflow.

param environmentName string
param tags object

@description('Region of the resource. In the EU, Content Understanding runs only in Sweden Central and West Europe.')
@allowed(['swedencentral', 'westeurope'])
param location string

@description('Principal ID of the application identity; may analyse documents and create its analyzer.')
param appPrincipalId string

@description('Object IDs of Entra users (developers) who may run the recognition from their own machine for a trial. Empty in normal operation.')
param developerPrincipalIds array = []

@description('Resource ID of the Log Analytics workspace that receives the audit logs.')
param logWorkspaceId string

@description('Chat model of the analyzer; must be supported by Content Understanding and offered as Data Zone Standard (EU) in the region. gpt-6.1-sol is the chosen model: supported by Content Understanding and with Data Zone quota in the subscription. A deployment of an earlier choice is not removed by a rollout; it costs nothing unused.')
param completionModel string = 'gpt-6.1-sol'

param completionModelVersion string = '2026-09-29'

@description('Embedding model Content Understanding wants mapped; charged only when training with labelled data.')
param embeddingModel string = 'text-embedding-3-large'

param embeddingModelVersion string = '1'

@description('Rate limit of each deployment in thousands of tokens per minute. Capacity costs nothing; usage is paid per token.')
param capacityThousandTokensPerMinute int = 50

@description('Cheap chat model for simple decisions (the Vorprüfung of the Postfachimport, „Beleg oder nicht“), deployed next to the chat model. Empty: no second deployment; the application then uses the chat model for them. Optional because the Data Zone quota for it may be missing, which would stop the rollout.')
param cheapModel string = ''

param cheapModelVersion string = ''

@description('Rate limit of the cheap deployment in thousands of tokens per minute.')
param cheapCapacityThousandTokensPerMinute int = 50

// Cognitive Services User: data actions Microsoft.CognitiveServices/* – analyse, read and delete results, create the analyzer.
var cognitiveServicesUser = 'a97b65f3-24c7-4388-baec-2e87135dc908'

resource account 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: 'ai-${environmentName}'
  location: location
  tags: tags
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  properties: {
    // Needed for sign-in with Entra ID; it is also the host name of the endpoint.
    customSubDomainName: 'ai-${environmentName}'
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
    }
  }
}

// Data Zone Standard keeps the processing of the model calls inside the EU data zone.
resource completion 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: account
  name: completionModel
  sku: {
    name: 'DataZoneStandard'
    capacity: capacityThousandTokensPerMinute
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: completionModel
      version: completionModelVersion
    }
    versionUpgradeOption: 'OnceNewDefaultVersionAvailable'
  }
}

// Deployments of one account are created one after the other; in parallel the service refuses them.
resource embedding 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: account
  name: embeddingModel
  dependsOn: [completion]
  sku: {
    name: 'DataZoneStandard'
    capacity: capacityThousandTokensPerMinute
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: embeddingModel
      version: embeddingModelVersion
    }
    versionUpgradeOption: 'OnceNewDefaultVersionAvailable'
  }
}

// Same shape as the chat deployment; created after the other two, one after the other.
resource cheap 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = if (!empty(cheapModel)) {
  parent: account
  name: empty(cheapModel) ? 'none' : cheapModel
  dependsOn: [embedding]
  sku: {
    name: 'DataZoneStandard'
    capacity: cheapCapacityThousandTokensPerMinute
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: cheapModel
      version: cheapModelVersion
    }
    versionUpgradeOption: 'OnceNewDefaultVersionAvailable'
  }
}

resource appMayAnalyse 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: account
  name: guid(account.id, appPrincipalId, cognitiveServicesUser)
  properties: {
    principalId: appPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cognitiveServicesUser)
  }
}

resource developerMayAnalyse 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for principalId in developerPrincipalIds: {
    scope: account
    name: guid(account.id, principalId, cognitiveServicesUser)
    properties: {
      principalId: principalId
      principalType: 'User'
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cognitiveServicesUser)
    }
  }
]

// Who called what and when, and the metrics; no document content. Request and response logs stay off on purpose.
resource auditLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  scope: account
  name: 'ai-to-log-analytics'
  properties: {
    workspaceId: logWorkspaceId
    logs: [
      {
        categoryGroup: 'audit'
        enabled: true
      }
    ]
    metrics: [
      {
        category: 'AllMetrics'
        enabled: true
      }
    ]
  }
}

output endpoint string = account.properties.endpoint

// The Azure OpenAI endpoint of the same resource, which the Assistent calls (v1 API); built from the subdomain of the resource.
output openAiEndpoint string = 'https://${account.properties.customSubDomainName}.openai.azure.com/'
output completionModel string = completionModel
output completionDeployment string = completion.name
output embeddingModel string = embeddingModel
output embeddingDeployment string = embedding.name
// The deployment is named after its model, like the other two; empty when there is none.
output cheapDeployment string = empty(cheapModel) ? '' : cheap!.name
