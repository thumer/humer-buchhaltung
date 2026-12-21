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

// A GitHub variable that is not set reaches the workflow as an empty string, not as a missing one; so the defaults
// below are applied for an empty value as well, not only through the second argument of readEnvironmentVariable.
//
// Cheap chat model next to the chat model, for the Vorprüfung of the Postfachimport. Only with a model name; without
// one nothing changes (the quota for it in the EU data zone may be missing, which would stop the rollout).
var guenstigeModellVersion = readEnvironmentVariable('ASSISTENT_GUENSTIGES_MODELL_VERSION', '')
var guenstigeKapazitaet = readEnvironmentVariable('ASSISTENT_GUENSTIGES_KAPAZITAET', '')
param assistentGuenstigesModell = readEnvironmentVariable('ASSISTENT_GUENSTIGES_DEPLOYMENT', '')
param assistentGuenstigesModellVersion = empty(guenstigeModellVersion) ? '2026-09-22' : guenstigeModellVersion
param assistentGuenstigeKapazitaet = empty(guenstigeKapazitaet) ? 50 : int(guenstigeKapazitaet)
param assistentGuenstigePreisEingabe = readEnvironmentVariable('ASSISTENT_GUENSTIGE_PREISE_EINGABE', '')
param assistentGuenstigePreisGecacht = readEnvironmentVariable('ASSISTENT_GUENSTIGE_PREISE_GECACHT', '')
param assistentGuenstigePreisAusgabe = readEnvironmentVariable('ASSISTENT_GUENSTIGE_PREISE_AUSGABE', '')
param assistentGuenstigePreisStand = readEnvironmentVariable('ASSISTENT_GUENSTIGE_PREISE_STAND', '')

// Postfachimport: switched on only by the GitHub variable POSTFACH_ENABLED=true. Client IDs are no secrets; the
// client secrets are put into the Key Vault by a person, whose Entra object ID may come from a GitHub variable.
param deployPostfach = toLower(readEnvironmentVariable('POSTFACH_ENABLED', '')) == 'true'
param postfachMicrosoftClientId = readEnvironmentVariable('POSTFACH_MICROSOFT_CLIENT_ID', '')
var postfachAuthority = readEnvironmentVariable('POSTFACH_MICROSOFT_AUTHORITY', '')
param postfachMicrosoftAuthority = empty(postfachAuthority) ? 'consumers' : postfachAuthority
param postfachMicrosoftResponseMode = toLower(readEnvironmentVariable('POSTFACH_MICROSOFT_RESPONSE_MODE', ''))
param postfachGoogleClientId = readEnvironmentVariable('POSTFACH_GOOGLE_CLIENT_ID', '')
param postfachGoogleResponseMode = toLower(readEnvironmentVariable('POSTFACH_GOOGLE_RESPONSE_MODE', ''))
param postfachVaultAdminPrincipalId = readEnvironmentVariable('POSTFACH_SECRETS_ADMIN_OBJECT_ID', '')
