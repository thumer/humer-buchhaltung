namespace HumerBuchhaltung.Uebernahme;

// Named on purpose, like the backup tool: the tests see this assembly next to others with a "Program".
internal static class EntryPoint
{
    private static int Main(string[] args) => Cli.Run(args, Console.Out, Console.Error, TimeProvider.System);
}
