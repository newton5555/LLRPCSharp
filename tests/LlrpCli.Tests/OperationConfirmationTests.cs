using LlrpCli.Commands;

namespace LlrpCli.Tests;

public sealed class OperationConfirmationTests
{
    [Fact]
    public void ChallengeBindsConnectionOperationArgumentsAndStateAndIsSingleUse()
    {
        var ledger = new OperationConfirmation();
        var state = new { Value = 1 };
        string[] args = ["1", "on"];
        var challenge = ledger.Issue("a", "gpo.set", args, OperationRisk.Review, state);
        Assert.False(ledger.Consume("b", "gpo.set", args, OperationRisk.Review, state, challenge.Token));
        Assert.False(ledger.Consume("a", "gpo.set", args, OperationRisk.Review, state, challenge.Token));
        challenge = ledger.Issue("a", "gpo.set", args, OperationRisk.Review, state);
        Assert.False(ledger.Consume("a", "configuration.set", args, OperationRisk.Review, state, challenge.Token));
        challenge = ledger.Issue("a", "gpo.set", args, OperationRisk.Review, state);
        Assert.False(ledger.Consume("a", "gpo.set", ["2", "on"], OperationRisk.Review, state, challenge.Token));
        challenge = ledger.Issue("a", "gpo.set", args, OperationRisk.Review, state);
        Assert.False(ledger.Consume("a", "gpo.set", args, OperationRisk.Review, new { Value = 2 }, challenge.Token));
        challenge = ledger.Issue("a", "gpo.set", args, OperationRisk.Review, state);
        Assert.True(ledger.Consume("a", "gpo.set", args, OperationRisk.Review, state, challenge.Token));
        Assert.False(ledger.Consume("a", "gpo.set", args, OperationRisk.Review, state, challenge.Token));
    }

    [Fact]
    public void StrongConfirmationRequiresExactPhraseAndExpires()
    {
        var clock = new TestClock();
        var ledger = new OperationConfirmation(clock);
        string[] args = ["target"];
        const string phrase = "IRREVERSIBLE target";
        var challenge = ledger.Issue("a", "tag.kill", args, OperationRisk.Strong, null, phrase);
        Assert.False(ledger.Consume("a", "tag.kill", args, OperationRisk.Strong, null, challenge.Token));
        challenge = ledger.Issue("a", "tag.kill", args, OperationRisk.Strong, null, phrase);
        Assert.False(ledger.Consume("a", "tag.kill", args, OperationRisk.Strong, null, challenge.Token, "irreversible target"));
        challenge = ledger.Issue("a", "tag.kill", args, OperationRisk.Strong, null, phrase);
        Assert.True(ledger.Consume("a", "tag.kill", args, OperationRisk.Strong, null, challenge.Token, phrase));
        challenge = ledger.Issue("a", "tag.kill", args, OperationRisk.Strong, null, phrase);
        clock.Now = clock.Now.AddMinutes(2);
        Assert.False(ledger.Consume("a", "tag.kill", args, OperationRisk.Strong, null, challenge.Token, phrase));
    }

    [Fact]
    public void NewPreviewAndExplicitInvalidationReplaceOlderChallenge()
    {
        var ledger = new OperationConfirmation();
        var first = ledger.Issue("a", "configuration.set", ["x"], OperationRisk.Review, null);
        var second = ledger.Issue("a", "gpo.set", ["1"], OperationRisk.Review, null);
        Assert.NotEqual(first.Token, second.Token);
        Assert.False(ledger.Consume("a", "configuration.set", ["x"], OperationRisk.Review, null, first.Token));
        var latest = ledger.Issue("a", "gpo.set", ["1"], OperationRisk.Review, null);
        ledger.Invalidate();
        Assert.False(ledger.Consume("a", "gpo.set", ["1"], OperationRisk.Review, null, latest.Token));
        Assert.Throws<CliUsageException>(() => OperationConfirmation.Parse(["target", "--yes"]));
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
