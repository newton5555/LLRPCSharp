using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using LlrpCli.Commands;
using LlrpSdk;

namespace LlrpCli;

internal enum OperationRisk { Direct, Review, Strong }

internal sealed record ConfirmationChallenge(string Token, OperationRisk Risk, string? Authorization);
internal sealed record ConfirmationArguments(string[] Values, string? Token, string? Authorization);

/// <summary>One pending, one-use challenge per interactive command context. No execution authority.</summary>
internal sealed class OperationConfirmation(TimeProvider? clock = null)
{
    private sealed record Pending(ConfirmationChallenge Challenge, byte[] Digest, DateTimeOffset Expires);
    private static readonly ConditionalWeakTable<LlrpReader, OperationConfirmation> Fallback = new();
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private Pending? pending;

    public static OperationConfirmation For(LlrpReader reader) => Fallback.GetValue(reader, _ => new());
    public void Invalidate() => pending = null;

    public static ConfirmationArguments Parse(string[] args)
    {
        var (values, token) = ReaderConfigurationWorkflow.ParseConfirmation(args);
        int index = Array.FindIndex(values, a => a.Equals("--authorize", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return new(values, token, null);
        }
        if (token is null || index != values.Length - 2 || string.IsNullOrWhiteSpace(values[^1]))
        {
            throw new CliUsageException("Strong confirmation requires --authorize PHRASE --confirm TOKEN after the exact arguments.");
        }
        return new(values[..index], token, values[^1]);
    }

    private static byte[] Digest(string connectionId, string operation, string[] arguments, OperationRisk risk, object? state) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { connectionId, operation, arguments, risk, state }));

    public ConfirmationChallenge Issue(string connectionId, string operation, string[] arguments, OperationRisk risk,
        object? state, string? authorization = null)
    {
        if (risk == OperationRisk.Direct || (risk == OperationRisk.Strong) != !string.IsNullOrWhiteSpace(authorization))
        {
            throw new InvalidOperationException("Invalid confirmation policy.");
        }
        var challenge = new ConfirmationChallenge(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), risk, authorization);
        pending = new(challenge, Digest(connectionId, operation, arguments, risk, state), time.GetUtcNow().AddMinutes(2));
        return challenge;
    }

    public bool Consume(string connectionId, string operation, string[] arguments, OperationRisk risk, object? state,
        string? token, string? authorization = null)
    {
        var before = pending;
        Invalidate();
        return before is not null && time.GetUtcNow() < before.Expires &&
            before.Challenge.Risk == risk && token == before.Challenge.Token &&
            string.Equals(authorization, before.Challenge.Authorization, StringComparison.Ordinal) &&
            CryptographicOperations.FixedTimeEquals(before.Digest, Digest(connectionId, operation, arguments, risk, state));
    }
}
