using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;
using Meerkat.Ssh;
using Microsoft.Extensions.DependencyInjection;

namespace Meerkat.Plugins.Rollout.Tests;

/// <summary>When something may be rolled out, and what is said about how it went. The programs are stand-ins.</summary>
public class ControllerTests
{
    private const string Id = "blog";

    private static async Task<(Setup Setup, RolloutWidget Widget, Preview Preview)> PreviewedAsync(Action<RolloutTarget>? change = null)
    {
        var target = Setup.Blog();
        change?.Invoke(target);
        var setup = new Setup(target);
        var widget = await setup.StartAsync();
        await widget.Controller.PreviewAsync(Id);
        return (setup, widget, widget.Controller.PreviewOf(Id)!);
    }

    private static bool CanRollOut(RolloutWidget widget) => widget.Controller.CanRollOut(widget.Controller.Targets[0]);

    [Fact]
    public Task Rollout_LooksAgainAndHandsOverThePin() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        Assert.Equal(("4f2a9c1", (string?)null), (preview.Pin, preview.Problem));

        var result = await widget.Controller.RunAsync(Id, preview);

        Assert.Equal((true, "Team blog: rolled out. The run program ended with exit code 0."), (result.Succeeded, result.Message));
        Assert.Equal([FakePrograms.Preview, FakePrograms.Preview, FakePrograms.Deploy], setup.Programs.Started.Select(request => request.Command.Program));
        var run = setup.Programs.Started[^1];
        Assert.Equal(["--service", "blog"], run.Command.Arguments);
        Assert.Equal("4f2a9c1", run.Environment["MEERKAT_ROLLOUT_PIN"]);
        Assert.Equal(RunOutcome.Succeeded, setup.Store.Saved.Runs[Id].Outcome);
        Assert.Null(widget.Status);
        Assert.Empty(widget.Alerts);

        // One preview, one rollout.
        Assert.False(CanRollOut(widget));
        Assert.False((await widget.Controller.RunAsync(Id, preview)).Succeeded);
        Assert.Equal(1, setup.Programs.Count(FakePrograms.Deploy));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Rollout_StopsWhenSomethingNewCameIn() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Answers[FakePrograms.Preview] = () =>
            FakePrograms.Printed(FakePrograms.Commits.Replace("4f2a9c1", "aaaa000") + "\naaaa000 Not meant to go out yet");

        var result = await widget.Controller.RunAsync(Id, preview);

        Assert.False(result.Succeeded);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.Contains("Something changed", widget.Controller.NoticeOf(Id));
        Assert.Contains("Not meant to go out yet", widget.Controller.PreviewOf(Id)!.Text);
        Assert.Empty(setup.Store.Saved.Runs);

        // The new one can be read and confirmed.
        Assert.True((await widget.Controller.RunAsync(Id, widget.Controller.PreviewOf(Id)!)).Succeeded);
        Assert.Equal("aaaa000", setup.Programs.Started[^1].Environment["MEERKAT_ROLLOUT_PIN"]);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Rollout_StopsWhenTheSecondLookFails() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Answers[FakePrograms.Preview] = () => FakePrograms.Printed(string.Empty, 1, "no connection");

        Assert.False((await widget.Controller.RunAsync(Id, preview)).Succeeded);

        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.False(CanRollOut(widget));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Rollout_WithoutASecondLookRunsAtOnce() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync(target => target.LookAgain = false);

        Assert.True((await widget.Controller.RunAsync(Id, preview)).Succeeded);

        Assert.Equal(1, setup.Programs.Count(FakePrograms.Preview));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task APreview_GetsTooOld() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(CanRollOut(widget));
        setup.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.False(CanRollOut(widget));

        Assert.False((await widget.Controller.RunAsync(Id, preview)).Succeeded);

        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.Contains("too old", widget.Controller.NoticeOf(Id));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task APreview_DoesNotOutliveAChangeOfThePrograms() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();

        setup.Change(settings => settings.Targets[0].Run!.Arguments = ["--service", "everything"]);

        Assert.Null(widget.Controller.PreviewOf(Id));
        Assert.False((await widget.Controller.RunAsync(Id, preview)).Succeeded);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData("exit", "The preview ended with exit code 2.")]
    [InlineData("empty", "The preview printed nothing, so there is nothing to look at.")]
    [InlineData("long", "The preview is too long")]
    [InlineData("pin", "The preview printed a ROLLOUT-PIN: line that cannot be used.")]
    [InlineData("pins", "The preview printed a ROLLOUT-PIN: line that cannot be used.")]
    [InlineData("missing", "There is no program")]
    public Task APreview_ThatCannotBeTrustedAllowsNothing(string kind, string problem) => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        if (kind == "missing")
        {
            setup.Programs.Answers.Remove(FakePrograms.Preview);
        }
        else
        {
            setup.Programs.Answers[FakePrograms.Preview] = () => kind switch
            {
                "exit" => FakePrograms.Printed("half a list", 2),
                "empty" => FakePrograms.Printed("\n  "),
                "long" => FakePrograms.Printed("the end of it", isIncomplete: true),
                "pin" => FakePrograms.Printed("ROLLOUT-PIN: $(rm -rf)\nlist"),
                _ => FakePrograms.Printed("ROLLOUT-PIN: a\nROLLOUT-PIN: b"),
            };
        }

        var widget = await setup.StartAsync();
        await widget.Controller.PreviewAsync(Id);
        var preview = widget.Controller.PreviewOf(Id)!;

        Assert.StartsWith(problem, preview.Problem);
        Assert.False(CanRollOut(widget));
        Assert.False((await widget.Controller.RunAsync(Id, preview)).Succeeded);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AFailedRollout_IsAnErrorUntilDismissed_AndSurvivesARestart() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Answers[FakePrograms.Deploy] = () => FakePrograms.Printed("pulling", 17, "build failed");
        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;

        var result = await widget.Controller.RunAsync(Id, preview);

        Assert.Equal((false, "The run program ended with exit code 17."), (result.Succeeded, result.Detail));
        Assert.Contains("build failed", widget.Controller.RunLogOf(Id)!.Text);
        Assert.Equal(new WidgetStatus("Rollout", "failed", WidgetSeverity.Error), widget.Status);
        var alert = Assert.Single(widget.Alerts);
        Assert.Equal(("Rollout of Team blog failed", WidgetSeverity.Error), (alert.Title, alert.Severity));
        Assert.True(changes > 0);

        // Looking again does not make it go away.
        await widget.Controller.PreviewAsync(Id);
        Assert.Single(widget.Alerts);
        await widget.StopAsync(CancellationToken.None);

        var again = await setup.StartAsync();
        Assert.Single(again.Alerts);
        again.Controller.Dismiss(Id);
        Assert.Null(again.Status);
        Assert.Empty(again.Alerts);
        await again.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Running_ShowsAChip_AndCancellingIsNotAnAlert() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Pending[FakePrograms.Deploy] = new TaskCompletionSource<ProgramResult>();

        var run = widget.Controller.RunAsync(Id, preview);
        Assert.Equal(new WidgetStatus("Rollout", "running", WidgetSeverity.Ok), widget.Status);

        // Nothing else starts for the target meanwhile.
        await widget.Controller.PreviewAsync(Id);
        Assert.Equal(2, setup.Programs.Count(FakePrograms.Preview));
        widget.Controller.Cancel(Id);
        Assert.False((await run).Succeeded);

        Assert.Equal(RunOutcome.Cancelled, setup.Store.Saved.Runs[Id].Outcome);
        Assert.Null(widget.Status);
        Assert.Empty(widget.Alerts);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Cancelling_TheSecondLookRollsNothingOut() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Pending[FakePrograms.Preview] = new TaskCompletionSource<ProgramResult>();

        var run = widget.Controller.RunAsync(Id, preview);
        widget.Controller.Cancel(Id);

        Assert.False((await run).Succeeded);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.Empty(setup.Store.Saved.Runs);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task ARolloutCutShort_HasNoKnownOutcome() => Headless.Run(async () =>
    {
        var (setup, widget, preview) = await PreviewedAsync();
        setup.Programs.Pending[FakePrograms.Deploy] = new TaskCompletionSource<ProgramResult>();
        var run = widget.Controller.RunAsync(Id, preview);

        await widget.StopAsync(CancellationToken.None);
        Assert.False((await run).Succeeded);
        Assert.Equal(RunOutcome.Interrupted, setup.Store.Saved.Runs[Id].Outcome);

        // And so is one Meerkat never saw the end of.
        setup.Change(settings => settings.Runs[Id] = new RunRecord { StartedAt = Setup.Start, Outcome = RunOutcome.Running });
        var again = await setup.StartAsync();

        Assert.Equal(RunOutcome.Interrupted, setup.Store.Saved.Runs[Id].Outcome);
        Assert.Equal(new WidgetStatus("Rollout", "unknown", WidgetSeverity.Warning), again.Status);
        Assert.Equal("Rollout of Team blog: outcome unknown", Assert.Single(again.Alerts).Title);
        Assert.False(again.Controller.CanRollOut(again.Controller.Targets[0]));
        await again.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheMachine_OfABoundTargetOpensTheTabAndPreviews() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("other", "other", true)));
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("web", "web-server", false)));

        var action = Assert.Single(widget.GetMachineActions(new WidgetMachine("web", "web-server", true)));
        Assert.Equal(("rollout", "Roll out Team blog …", "Roll out to a server"), (action.Id, action.Title, action.SearchTitle));
        Assert.Null(action.Chooser);
        var result = await action.Run(null, CancellationToken.None);

        Assert.Equal(WidgetActionResult.Done, result);
        Assert.Equal(["rollout"], setup.Overlay.Shown);
        Assert.Equal([FakePrograms.Preview], setup.Programs.Started.Select(request => request.Command.Program));
        await widget.StopAsync(CancellationToken.None);
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("web", "web-server", true)));
    });

    [Fact]
    public Task TheMachine_WithSeveralTargetsAsksWhich() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;
        setup.Change(settings => settings.Targets.Add(Setup.Blog("wiki", "Wiki")));
        Assert.True(changes > 0);

        var action = Assert.Single(widget.GetMachineActions(new WidgetMachine("web", "web-server", true)));
        Assert.Equal("Roll out …", action.Title);
        var choices = await action.Chooser!.Load(CancellationToken.None);
        Assert.Equal(["Team blog", "Wiki"], choices.Choices.Select(choice => choice.Title));
        await action.Run(choices.Choices[1], CancellationToken.None);

        Assert.NotNull(widget.Controller.PreviewOf("wiki"));
        Assert.Null(widget.Controller.PreviewOf(Id));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheSearch_OffersThePreviewOnly() => Headless.Run(async () =>
    {
        var half = Setup.Blog("half", "Half set up");
        half.Preview = null;
        var setup = new Setup(Setup.Blog(), half);
        var widget = await setup.StartAsync();

        var action = Assert.Single(widget.Actions);
        var target = Assert.Single(action.Targets!().Single().Targets);
        await action.Run(target, CancellationToken.None);

        Assert.Equal("Preview a rollout", action.Title);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.NotNull(widget.Controller.PreviewOf(Id));
        await widget.Controller.PreviewAsync("half");
        Assert.Null(widget.Controller.PreviewOf("half"));
        await widget.StopAsync(CancellationToken.None);
    });

    // The real runner with harmless scripts: what is previewed, and what the run program receives.
    [Fact]
    public Task WithRealPrograms_ThePinArrivesAndAFailureIsOne() => Headless.Run(async () =>
    {
        var target = Setup.Blog(machine: null);
        target.Preview = new CommandSpec { Program = "/bin/sh", Arguments = ["-c", "echo 'ROLLOUT-PIN: abc123'; echo 'one commit'"] };
        target.Run = new CommandSpec { Program = "/bin/sh", Arguments = ["-c", "echo \"rolling out $MEERKAT_ROLLOUT_PIN\"; echo 'it broke' >&2; exit 4"] };
        var setup = new Setup(target);
        var widget = new RolloutWidget(setup.Store, setup.Overlay, setup.Machines, new RolloutEnvironment(new ProgramRunner(), setup.Time));
        await widget.StartAsync(CancellationToken.None);
        await widget.Controller.PreviewAsync(Id);

        var result = await widget.Controller.RunAsync(Id, widget.Controller.PreviewOf(Id)!);

        Assert.Equal((false, "The run program ended with exit code 4."), (result.Succeeded, result.Detail));
        Assert.Equal(["it broke", "rolling out abc123"], widget.Controller.RunLogOf(Id)!.Text.Split('\n').Order());
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Widget_IsCreatedFromWhatMeerkatOffers() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var services = new ServiceCollection()
            .AddSingleton<IWidgetSettingsStore>(setup.Store)
            .AddSingleton<IOverlayCommands>(setup.Overlay)
            .AddSingleton<MachineRegistry>(setup.Machines)
            .AddSingleton<IOverlayWidget, RolloutWidget>()
            .BuildServiceProvider();

        var widget = services.GetRequiredService<IOverlayWidget>();

        Assert.Equal(("rollout", "Rollout"), (widget.Id, widget.Title));
        await widget.StartAsync(CancellationToken.None);
        Assert.Null(widget.Status);
        Assert.NotNull(widget.View);
        Assert.NotNull(widget.HeaderView);
        await widget.StopAsync(CancellationToken.None);
    });
}
