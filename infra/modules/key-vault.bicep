// Key Vault of the Postfachimport: the two OAuth client secrets (put there by a person) and the refresh token of
// each connected mailbox (written by the application). No access policies and no keys: access only through
// Entra identities and Azure RBAC.
//
// Purge protection stays off on purpose and is not set at all (once on, it can never be switched off again):
// disconnecting a mailbox deletes its token and purges it, so it is really gone and not kept for the retention days.

@minLength(3)
@maxLength(24)
param name string
param location string
param tags object

@description('Principal ID of the application identity; reads the client secrets, writes, deletes and purges the tokens.')
param appPrincipalId string

@description('Object IDs of Entra users who put the client secrets into the vault. Empty: nobody but the application.')
param secretsAdminPrincipalIds array = []

@description('Resource ID of the Log Analytics workspace that receives the audit logs.')
param logWorkspaceId string

@description('Days a deleted secret or the deleted vault can be recovered; 7 is the minimum. Cannot be changed after creation.')
@minValue(7)
@maxValue(90)
param softDeleteRetentionDays int = 7

// Key Vault Secrets Officer: data actions Microsoft.KeyVault/vaults/secrets/* – get, set, delete and purge secrets.
var keyVaultSecretsOfficer = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource vault 'Microsoft.KeyVault/vaults@2026-05-15' = {
  name: name
  location: location
  tags: tags
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: softDeleteRetentionDays
    enabledForDeployment: false
    enabledForDiskEncryption: false
    enabledForTemplateDeployment: false
    // Reachable like App Service, storage and the Belegerkennung: the application has no virtual network.
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      bypass: 'AzureServices'
    }
  }
}

resource appMayUseSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, appPrincipalId, keyVaultSecretsOfficer)
  properties: {
    principalId: appPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsOfficer)
  }
}

resource adminMaySetSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for principalId in secretsAdminPrincipalIds: {
    scope: vault
    name: guid(vault.id, principalId, keyVaultSecretsOfficer)
    properties: {
      principalId: principalId
      principalType: 'User'
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsOfficer)
    }
  }
]

// Who read, wrote or deleted which secret and when; never a secret value.
resource auditLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  scope: vault
  name: 'kv-to-log-analytics'
  properties: {
    workspaceId: logWorkspaceId
    logs: [
      {
        category: 'AuditEvent'
        enabled: true
      }
    ]
  }
}

output name string = vault.name
output uri string = vault.properties.vaultUri
