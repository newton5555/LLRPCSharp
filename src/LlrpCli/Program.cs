using System.Text;

namespace LlrpCli;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        var app = new LlrpCliApplication();
        bool device = args.Length > 0 && (Commands.OneShotDeviceCommands.Matches(args[0])
            || args[0].ToLowerInvariant() is "inventory" or "status" or "caps");
        if (!device) { return app.Run(args, Console.Out, Console.Error); }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try { return app.Run(args, Console.Out, Console.Error, cancellation.Token); }
        finally { Console.CancelKeyPress -= handler; }
    }
}
