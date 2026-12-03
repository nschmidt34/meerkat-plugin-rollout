using Meerkat.Plugins.Rollout.Programs;

namespace Meerkat.Plugins.Rollout.Tests;

/// <summary>The real runner, with harmless programs of this computer.</summary>
public class ProgramRunnerTests
{
    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(20);

    private static ProgramRequest Request(string program, params string[] arguments) =>
        new(new CommandSpec { Program = program, Arguments = [.. arguments] }, Plenty);

    private static ProgramRequest Shell(string script) => Request("/bin/sh", "-c", script);

    private static Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log = null, CancellationToken cancellationToken = default) =>
        new ProgramRunner { DrainTimeout = TimeSpan.FromMilliseconds(500) }.RunAsync(request, log, cancellationToken);

    [Fact]
    public async Task Arguments_ArriveAsTheyAre_WithoutAShell()
    {
        var result = await RunAsync(Request("printf", "[%s]\\n", "a b", "$HOME", "; echo no", "*"));

        Assert.True(result.Succeeded);
        Assert.Equal("[a b]\n[$HOME]\n[; echo no]\n[*]", result.Output);
    }

    [Fact]
    public async Task BothStreamsAndTheExitCode_AreReported()
    {
        var log = new OutputLog();

        var result = await RunAsync(Shell("echo out; echo err >&2; printf '\\033[31mred\\033[0m\\n'; printf '1%%\\r2%%\\r\\n'; exit 3"), log);

        Assert.Equal((ProgramEnd.Exited, 3, false), (result.End, result.ExitCode, result.Succeeded));
        Assert.Equal("out\nred\n2%", result.Output);
        Assert.Equal("err", result.Error);
        Assert.Equal(["2%", "err", "out", "red"], log.Text.Split('\n').Order());
    }

    [Fact]
    public async Task AProgramThatAsks_GetsNoAnswer()
    {
        var result = await RunAsync(Shell("read answer; echo \"got:$answer\""));

        Assert.Equal("got:", result.Output);
    }

    [Fact]
    public async Task NothingRuns_WhenThereIsNoSuchProgram()
    {
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request("no-such-program-here"))).End);
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request("bin/sh"))).End);
        Assert.Equal(ProgramEnd.NotStarted, (await RunAsync(Request("/etc/hostname"))).End);
    }

    [Fact]
    public void Names_AreLookedUpInThePathOnly()
    {
        Assert.Equal("/bin/sh", ProgramRunner.Find("sh", ".:relative:/bin", "/home/x"));
        Assert.Null(ProgramRunner.Find("sh", ".", "/home/x"));
        Assert.Equal("/home/x/tool", ProgramRunner.ExpandHome("~/tool", "/home/x"));
    }

    [Fact]
    public async Task ATooLongRunIsStopped_AndSoIsACancelledOne()
    {
        var slow = Shell("sleep 30") with { Timeout = TimeSpan.FromMilliseconds(300) };
        Assert.Equal(ProgramEnd.TimedOut, (await RunAsync(slow)).End);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        Assert.Equal(ProgramEnd.Cancelled, (await RunAsync(Shell("sleep 30"), null, cancel.Token)).End);
    }

    [Fact]
    public async Task SomethingLeftBehindWithTheOutput_DoesNotHoldItUp()
    {
        var started = DateTime.UtcNow;

        var result = await RunAsync(Shell("sleep 5 & echo done"));

        Assert.True(result.Succeeded);
        Assert.True(result.IsOutputIncomplete);
        Assert.Equal("done", result.Output);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task MuchOutput_IsCutAndSaidSo()
    {
        var log = new OutputLog();

        var result = await RunAsync(Request("seq", "5000"), log);

        Assert.True(result.IsOutputIncomplete);
        Assert.True(log.IsTruncated);
        Assert.EndsWith("\n5000", result.Output);
    }

    [Fact]
    public async Task Environment_IsSetAndRemoved()
    {
        var request = Shell("echo \"$ROLLOUT_TEST-${HOME-unset}\"") with
        {
            Environment = new Dictionary<string, string?> { ["ROLLOUT_TEST"] = "yes", ["HOME"] = null },
        };

        Assert.Equal("yes-unset", (await RunAsync(request)).Output);
    }
}
