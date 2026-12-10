using LlrpSdk;

namespace LlrpCli.Commands;

/// <summary>Host-neutral result of a CLI device action. Rendering is not its success contract.</summary>
internal sealed record DeviceCommandResult(int ExitCode, object? Data)
{
    public bool Success => ExitCode == 0;
    public static DeviceCommandResult Ok(object? data = null) => new(0, data);
    public static DeviceCommandResult Validation(SettingsValidationResult validation) =>
        new(validation.IsValid ? 0 : 3, new { diagnostics = validation.Diagnostics });
    public static DeviceCommandResult Tag(TagAccessResult result) =>
        new(result.Success ? 0 : 1, new
        {
            epc = result.Tag.EpcHex,
            tid = result.Tag.TidHex,
            antenna = result.Tag.AntennaId,
            operation = result.Operation,
            readDataHex = result.ReadDataHex,
        });
    public static DeviceCommandResult Sequence(TagAccessSequenceResult result, int expectedCount)
    {
        bool success = result.Operations.Count == expectedCount && result.Operations.All(static op => op.Success);
        return new(success ? 0 : 1, new
        {
            epc = result.Tag.EpcHex,
            tid = result.Tag.TidHex,
            antenna = result.Tag.AntennaId,
            expectedCount,
            operations = result.Operations,
        });
    }
}
