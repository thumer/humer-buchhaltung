using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Application.Backup;

public static partial class DocumentNames
{
    /// <summary>Letters, digits, dot, hyphen and underscore; no folders, nothing that could leave the storage.</summary>
    public static bool IsValid(string? name) => name is not null && Shape().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,199}$")]
    private static partial Regex Shape();
}
