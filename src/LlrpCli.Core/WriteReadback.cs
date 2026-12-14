namespace LlrpCli;

internal sealed record WriteReadbackResult<T>(string Outcome, T? Value) where T : struct;

/// <summary>Classifies only post-acknowledgement readback. Never repeats the write.</summary>
internal static class WriteReadback
{
    public static async Task<WriteReadbackResult<T>> VerifyAsync<T>(
        Func<Task<T?>> read, Func<T, bool> matches) where T : struct
    {
        try
        {
            var value = await read();
            return value.HasValue
                ? new(matches(value.Value) ? "verified" : "readback_mismatch", value)
                : new("readback_unavailable", null);
        }
        catch (Exception)
        {
            return new("readback_unavailable", null);
        }
    }
}
