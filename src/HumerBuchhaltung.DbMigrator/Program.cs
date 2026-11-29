using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

// Brings a database to the current schema and, when asked, gives the application's
// managed identity access to it. Run by the deployment workflow with the deployer's
// Entra sign-in, and locally against LocalDB.
//
//   dotnet run --project src/HumerBuchhaltung.DbMigrator -- --connection "<connection string>"
//       [--app-identity-name <name> --app-identity-client-id <guid>]
//       [--recreate true]   (local *_Demo and *_Dev databases only: delete first, then create anew)
//
// The connection string may also come from the environment variable HB_MIGRATE_SQL.

var arguments = ParseArguments(args);
var connectionString = arguments.GetValueOrDefault("connection")
    ?? Environment.GetEnvironmentVariable("HB_MIGRATE_SQL");

if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Missing connection string. Pass --connection or set HB_MIGRATE_SQL.");
    return 2;
}

var identityName = arguments.GetValueOrDefault("app-identity-name");
var identityClientId = arguments.GetValueOrDefault("app-identity-client-id");
if (string.IsNullOrWhiteSpace(identityName) != string.IsNullOrWhiteSpace(identityClientId))
{
    Console.Error.WriteLine("--app-identity-name and --app-identity-client-id must be given together.");
    return 2;
}

await using var context = StandaloneAppDbContext.Create(connectionString);

// "--recreate true" starts over with an empty database. Only for local throwaway databases:
// the name must say so, which keeps this far away from anything with real data.
if (string.Equals(arguments.GetValueOrDefault("recreate"), "true", StringComparison.OrdinalIgnoreCase))
{
    var database = context.Database.GetDbConnection().Database;
    if (!database.EndsWith("_Demo", StringComparison.Ordinal) && !database.EndsWith("_Dev", StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"--recreate is only allowed for databases named *_Demo or *_Dev, not '{database}'.");
        return 2;
    }

    Console.WriteLine($"Deleting database '{database}' to start over.");
    await context.Database.EnsureDeletedAsync();
}

var pending = (await context.Database.GetPendingMigrationsAsync()).ToList();
Console.WriteLine(pending.Count == 0
    ? "Schema is up to date."
    : $"Applying {pending.Count} migration(s): {string.Join(", ", pending)}");
await context.Database.MigrateAsync();

if (!string.IsNullOrWhiteSpace(identityName))
{
    if (!Guid.TryParse(identityClientId, out var clientId))
    {
        Console.Error.WriteLine("--app-identity-client-id is not a GUID.");
        return 2;
    }

    await AppIdentityAccess.GrantAsync(context, identityName, clientId);
    Console.WriteLine($"Database access granted to '{identityName}'.");
}

Console.WriteLine("Done.");
return 0;

static Dictionary<string, string> ParseArguments(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var index = 0; index + 1 < args.Length; index += 2)
    {
        if (!args[index].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Unexpected argument '{args[index]}'.");
        }

        result[args[index][2..]] = args[index + 1];
    }

    return result;
}
