using Spectre.Console;

namespace LlrpCli;

internal static class CliConnectionOptionsRendering
{
    public static void RenderVendorMode(this CliConnectionOptions options, IAnsiConsole console)
    {
        console.MarkupLine(options.VendorMode switch
        {
            VendorExtensionMode.None => "[grey]Vendor mode:[/] [yellow]disabled (pure standard LLRP mode)[/]",
            VendorExtensionMode.Impinj => "[grey]Vendor mode:[/] [springgreen2]forced Impinj mode[/]",
            VendorExtensionMode.Seuic => "[grey]Vendor mode:[/] [springgreen2]forced Seuic mode[/]",
            VendorExtensionMode.Zebra => "[grey]Vendor mode:[/] [springgreen2]forced Zebra mode[/]",
            _ => "[grey]Vendor mode:[/] [deepskyblue1]auto-detect (match on connect)[/]",
        });
    }
}
