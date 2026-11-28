using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.Infrastructure.Tests.Persistence;

/// <summary>
/// In Azure the application signs in to SQL with its managed identity and the deployment
/// workflow with the deployer's Entra sign-in. Since Microsoft.Data.SqlClient 7 this needs
/// the separate package Microsoft.Data.SqlClient.Extensions.Azure. These tests fail when
/// that package is missing, long before a deployment would.
/// </summary>
[TestClass]
public sealed class EntraAuthenticationTests
{
    [TestMethod]
    [DataRow(SqlAuthenticationMethod.ActiveDirectoryManagedIdentity)]
    [DataRow(SqlAuthenticationMethod.ActiveDirectoryDefault)]
    public void EntraSignIn_ProviderIsAvailable(SqlAuthenticationMethod method)
    {
        var provider = SqlAuthenticationProvider.GetProvider(method);

        Assert.IsNotNull(provider, $"No authentication provider is registered for {method}.");
    }
}
