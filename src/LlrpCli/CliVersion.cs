using System.Reflection;

namespace LlrpCli;

internal static class CliVersion
{
    internal static string Display { get; } =
        typeof(CliVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+', 2)[0]
        ?? typeof(CliVersion).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";
}
