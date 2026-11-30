using './main.bicep'

// Values without any personal or account reference live here.
// Subscription, tenant and the deployer identity come from GitHub variables in the workflow.

param environmentName = 'humer-buchhaltung'
param appServicePlanName = 'ASP-P0V3-default'
param appServicePlanResourceGroup = 'rg-shared'

param deployerPrincipalId = readEnvironmentVariable('DEPLOYER_PRINCIPAL_ID', '')
param deployerName = readEnvironmentVariable('DEPLOYER_NAME', '')
param initialAdminEmail = readEnvironmentVariable('INITIAL_ADMIN_EMAIL', '')

// Belegerkennung (Azure AI Content Understanding) in the EU. The developer's Entra object ID for a
// trial from the development machine comes from a GitHub variable; empty means only the application.
param deployBelegerkennung = true
param belegerkennungLocation = 'swedencentral'
param belegerkennungDeveloperPrincipalId = readEnvironmentVariable('BELEGERKENNUNG_DEVELOPER_PRINCIPAL_ID', '')
