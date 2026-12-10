using System.Text.Json;
using LlrpSdk;

namespace LlrpCli.Commands;

/// <summary>Stable machine-readable contract for all one-shot device commands.</summary>
internal static class DeviceJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static int Write(TextWriter output, string command, DeviceCommandResult result)
    {
        output.WriteLine(JsonSerializer.Serialize(new
        {
            success = result.Success,
            command,
            exitCode = result.ExitCode,
            data = result.Data,
            error = result.Success ? null : result.ExitCode == 3 ? "validation" : "device_operation_failed",
        }, Options));
        return result.ExitCode;
    }

    public static int Failure(TextWriter output, string command, int code, string kind, string message, object? detail = null)
    {
        output.WriteLine(JsonSerializer.Serialize(new { success = false, command, exitCode = code, error = kind, message, detail }, Options));
        return code;
    }

    public static int Exception(TextWriter output, string command, Exception exception) => exception switch
    {
        CliUsageException => Failure(output, command, 2, "usage", exception.Message),
        LlrpResourceConflictException conflict => Failure(output, command, 1, "resource_conflict", conflict.Message,
            new { reason = conflict.Reason.ToString(), roSpecIds = conflict.RoSpecIds, accessSpecIds = conflict.AccessSpecIds }),
        LlrpResourceCapacityException capacity => Failure(output, command, 1, "resource_capacity", capacity.Message,
            new { capacity.ResourceType, capacity.Limit, capacity.Current, capacity.Required, takeoverPolicy = capacity.TakeoverPolicy.ToString(), capacity.Detail }),
        OperationCanceledException => Failure(output, command, 1, "cancelled", exception.Message),
        ArgumentException or FormatException or OverflowException or JsonException => Failure(output, command, 3, "validation", exception.Message),
        _ => Failure(output, command, 1, "runtime", exception.Message),
    };
}
