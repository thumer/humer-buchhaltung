using System.Runtime.InteropServices;

namespace HumerBuchhaltung.BackupTool;

// Named on purpose: the tests see this assembly next to the application, whose entry point is called "Program".
internal static class EntryPoint
{
    private static async Task<int> Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            // Lets a running download end cleanly; nothing half-written becomes a backup.
            eventArgs.Cancel = true;
            stop.Cancel();
        };

        // "docker stop" asks politely first; this makes the tool listen.
        using var sigterm = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            context =>
            {
                context.Cancel = true;
                stop.Cancel();
            });

        return await Cli.RunAsync(args, Console.Out, Console.Error, stop.Token);
    }
}
