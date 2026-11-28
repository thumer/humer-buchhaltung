// Azure SQL: server and database in the Basic tier.
// Entra sign-in only; there is no SQL password.

param serverName string
param databaseName string
param location string
param tags object

@description('Object ID of the identity that becomes Entra administrator of the server (the deployer).')
param adminPrincipalId string

@description('Display name of that identity.')
param adminName string

resource server 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: serverName
  location: location
  tags: tags
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'Application'
      login: adminName
      sid: adminPrincipalId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

// The App Service reaches the server from Azure addresses. Access still requires a valid
// Entra identity. GitHub-hosted runners are not covered by this rule; the deployment
// workflow opens the firewall for its own address and closes it again.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: server
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: server
  name: databaseName
  location: location
  tags: tags
  sku: {
    name: 'Basic'
    tier: 'Basic'
    capacity: 5
  }
  properties: {
    collation: 'Latin1_General_100_CI_AS'
    maxSizeBytes: 2147483648
    requestedBackupStorageRedundancy: 'Local'
  }
}

output serverFqdn string = server.properties.fullyQualifiedDomainName
output databaseName string = database.name
