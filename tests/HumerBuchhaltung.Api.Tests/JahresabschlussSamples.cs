using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>Closed years for tests of what a closed year refuses, recorded as the closing records them but without its checks.</summary>
internal static class JahresabschlussSamples
{
    /// <summary>Records that <paramref name="jahr"/> is closed for the Mandant; nothing is festgeschrieben by it.</summary>
    public static async Task SchliessenAsync(string connectionString, Guid mandantId, int jahr)
    {
        await using var context = StandaloneAppDbContext.Create(connectionString);
        context.Add(AbgeschlossenesJahr.Create(Guid.CreateVersion7(), mandantId, jahr, null, 0, BuchhaltungSamples.ByTester, new DateOnly(jahr + 1, 3, 1)));
        await context.SaveChangesAsync();
    }
}
