using LlrpSdk;

namespace LlrpCli;

/// <summary>Host-neutral, protocol-independent settings validation diagnostic.</summary>
internal sealed record SettingsDiagnosticSnapshot(string Code, string Severity, string Path, string Message)
{
    public static SettingsDiagnosticSnapshot Capture(SettingsDiagnostic diagnostic) =>
        new(diagnostic.Code, diagnostic.Severity.ToString(), diagnostic.Path, diagnostic.Message);
}
