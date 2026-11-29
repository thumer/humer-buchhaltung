// Alerts by e-mail when the application is down or fails repeatedly.
// Without an address nothing is created: an alert nobody receives is worse than none.

param environmentName string
param tags object

@description('Resource ID of the App Service the alerts watch.')
param appId string

@description('Who is told. Personal data: supplied by the workflow from a repository variable.')
param alertEmail string

resource notify 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-${environmentName}'
  location: 'global'
  tags: tags
  properties: {
    groupShortName: 'HumerBuch'
    enabled: true
    emailReceivers: [
      {
        name: 'administrator'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

// The App Service calls /api/health every minute; below 100 % the application or its database is down.
resource unhealthy 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-${environmentName}-unhealthy'
  location: 'global'
  tags: tags
  properties: {
    description: 'The health check of the application fails.'
    severity: 1
    enabled: true
    scopes: [appId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'health'
          metricName: 'HealthCheckStatus'
          timeAggregation: 'Average'
          operator: 'LessThan'
          threshold: 100
        }
      ]
    }
    actions: [
      {
        actionGroupId: notify.id
      }
    ]
  }
}

// A single failed request is not worth a message; several within a quarter of an hour are.
resource serverErrors 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-${environmentName}-server-errors'
  location: 'global'
  tags: tags
  properties: {
    description: 'The application answers repeatedly with server errors.'
    severity: 2
    enabled: true
    scopes: [appId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'http5xx'
          metricName: 'Http5xx'
          timeAggregation: 'Total'
          operator: 'GreaterThan'
          threshold: 5
        }
      ]
    }
    actions: [
      {
        actionGroupId: notify.id
      }
    ]
  }
}
