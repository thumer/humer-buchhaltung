namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// Keeps the transfer file out of every repository: it holds real names and amounts, and the
/// repository must never see them (AGENTS.md). A folder belongs to a repository when it or one of
/// its parents holds a ".git" folder or file (a worktree) or the solution of this application.
/// </summary>
internal static class TargetGuard
{
    private const string Solution = "HumerBuchhaltung.slnx";

    /// <summary>The root of the repository <paramref name="fullPath"/> lies in, or null when it lies in none.</summary>
    public static string? RepositoryContaining(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        for (var folder = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(fullPath)) ?? fullPath); folder is not null; folder = folder.Parent)
        {
            var git = Path.Combine(folder.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git) || File.Exists(Path.Combine(folder.FullName, Solution)))
            {
                return folder.FullName;
            }
        }

        return null;
    }
}
