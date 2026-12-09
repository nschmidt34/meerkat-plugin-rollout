using Avalonia.Controls;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;
using Meerkat.Plugins.Rollout.Views;

namespace Meerkat.Plugins.Rollout.Tests;

/// <summary>The tab and the settings page, driven with the mouse.</summary>
public class ViewTests
{
    private static Window Show(RolloutWidget widget) =>
        Headless.Show(new StackPanel { Children = { widget.HeaderView, widget.View } }, 640, 1200);

    private static Button Visible(Window window, string style) =>
        window.All<Button>().Single(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    private static bool Has(Window window, string style) =>
        window.All<Button>().Any(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    [Fact]
    public Task Rollout_NeedsThePreviewAndAYes() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        var window = Show(widget);
        Assert.False(Has(window, "rollOut"));
        Assert.Equal("on web-server", window.Classed<TextBlock>("machine").Text);

        window.Click(Visible(window, "preview"));
        Assert.Equal(FakePrograms.Commits, window.Classed<OutputBox>("previewOutput").Text);
        Assert.Equal("Preview of 12:00 · 5 lines · valid until 12:10", window.Classed<TextBlock>("previewTitle").Text);

        window.Click(Visible(window, "rollOut"));
        Assert.Equal("Roll out Team blog now?", window.Classed<TextBlock>("questionText").Text);
        Assert.Equal("deploy --service blog", window.Classed<TextBlock>("command").Text);
        window.Click(Visible(window, "cancel"));
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));

        setup.Programs.Pending[FakePrograms.Deploy] = new TaskCompletionSource<ProgramResult>();
        window.Click(Visible(window, "rollOut"));
        window.Click(Visible(window, "confirm"));
        Assert.Equal("Rolling out …", window.Classed<TextBlock>("runText").Text);
        Assert.False(Has(window, "preview"));
        Assert.False(Has(window, "rollOut"));
        Assert.True(Has(window, "stop"));

        setup.Programs.Pending[FakePrograms.Deploy].SetResult(FakePrograms.Printed("done", 1));
        await Headless.Until(() => !widget.Controller.IsAnyBusy, "the end of the rollout");
        Assert.StartsWith("Failed 2026-12-03 12:00. The run program ended with exit code 1.", window.Classed<TextBlock>("runText").Text);
        Assert.Equal("deploy started", window.Classed<OutputBox>("runOutput").Text);
        window.Click(Visible(window, "dismiss"));
        Assert.False(window.Classed<TextBlock>("runText").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AQuestion_IsTakenBackWhenThePreviewGetsOld() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        var window = Show(widget);
        window.Click(Visible(window, "preview"));
        window.Click(Visible(window, "rollOut"));

        setup.Time.Advance(TimeSpan.FromMinutes(11));
        widget.ViewModel.Update();
        Headless.Settle();

        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);
        Assert.False(Visible(window, "rollOut").IsEffectivelyEnabled);
        Assert.Equal("Preview of 12:00 · too old, look again", window.Classed<TextBlock>("previewTitle").Text);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AQuestion_DoesNotCarryOverToANewPreview() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        var window = Show(widget);
        window.Click(Visible(window, "preview"));
        window.Click(Visible(window, "rollOut"));

        await widget.Controller.PreviewAsync("blog");
        Headless.Settle();

        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AChange_ShowsTheNewPreviewAndSaysNothingWentOut() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        var window = Show(widget);
        window.Click(Visible(window, "preview"));
        window.Click(Visible(window, "rollOut"));
        setup.Programs.Answers[FakePrograms.Preview] = () => FakePrograms.Printed("something else");

        window.Click(Visible(window, "confirm"));

        Assert.StartsWith("Nothing was rolled out. Something changed", window.Classed<TextBlock>("notice").Text);
        Assert.Equal("something else", window.Classed<OutputBox>("previewOutput").Text);
        Assert.Equal(0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.True(Visible(window, "rollOut").IsEffectivelyEnabled);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Empty_PointsToTheSettings() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var widget = await setup.StartAsync();
        var window = Show(widget);

        window.Click(window.ButtonWith("Settings"));

        Assert.Equal(1, setup.Overlay.SettingsOpened);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsPage_AddsChangesAndRemoves() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var widget = await setup.StartAsync();
        var view = widget.SettingsPage.CreateView();
        var window = Headless.Show(view, 640, 1600);
        var page = (RolloutSettingsPageViewModel)view.DataContext!;

        window.Click(Visible(window, "add"));
        page.Editor!.Name = "Team blog";
        page.Editor.RunProgram = "deploy";
        window.Click(Visible(window, "save"));
        Assert.Contains("without a preview", window.Classed<TextBlock>("problem").Text);
        Assert.Empty(setup.Store.Saved.Targets);

        page.Editor.PreviewProgram = "show-pending";
        page.Editor.RunArguments = "--service\nmy blog";
        page.Editor.FreshMinutes = "90";
        window.Click(Visible(window, "save"));
        Assert.StartsWith("Preview valid for", page.Editor.Problem);
        page.Editor.FreshMinutes = "5";
        page.Editor.Machine = page.Editor.Machines.Single(choice => choice.Id == "web");
        window.Click(Visible(window, "save"));

        var saved = setup.Store.Saved.Targets.Single();
        Assert.Equal(["--service", "my blog"], saved.Run!.Arguments);
        Assert.Equal(("web", 5, 30, true), (saved.MachineId, saved.FreshMinutes, saved.TimeoutMinutes, saved.LookAgain));

        window.Click(Visible(window, "edit"));
        Assert.Equal("web", page.Editor!.Machine!.Id);
        setup.Machines.Save(new Meerkat.Ssh.SshMachine { Id = "db", Name = "database", Address = "192.0.2.11" });
        Assert.Equal(("web", 3), (page.Editor.Machine!.Id, page.Editor.Machines.Count));
        page.Editor.Machine = page.Editor.Machines[0];
        window.Click(Visible(window, "save"));
        Assert.Null(setup.Store.Saved.Targets.Single().MachineId);

        window.Click(window.ButtonWith("Open Machines page"));
        Assert.Equal(1, setup.Overlay.MachinesOpened);
        window.Click(Visible(window, "remove"));
        Assert.Empty(setup.Store.Saved.Targets);
        await widget.StopAsync(CancellationToken.None);
    });

    // The settings look for a program with a blank where it will be started: "~/" is the home folder.
    [Fact]
    public Task SettingsPage_TakesAProgramBelowHomeWithABlankInItsPath() => Headless.Run(async () =>
    {
        // Linux takes the home folder from HOME; Windows asks the system, so there the program lies in a
        // folder of its own below the real home folder, which is removed again.
        var home = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Directory.CreateTempSubdirectory("rollout-home-").FullName;
        var tools = Path.Combine(home, OperatingSystem.IsWindows() ? "rollout-test my tools" : "my tools");
        var before = Environment.GetEnvironmentVariable("HOME");
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("HOME", home);
            }

            // The stand-in program, under the name of a file of the user.
            TestTool.CopyTo(tools, "roll out");
            var shownFolder = "~/" + Path.GetRelativePath(home, tools).Replace('\\', '/');
            var setup = new Setup();
            var widget = await setup.StartAsync();
            var view = widget.SettingsPage.CreateView();
            var window = Headless.Show(view, 640, 1600);
            var page = (RolloutSettingsPageViewModel)view.DataContext!;
            window.Click(Visible(window, "add"));
            page.Editor!.Name = "Team blog";

            // A file that is not there, and arguments typed into the program field.
            foreach (var wrong in new[] { shownFolder + "/gone", shownFolder + "/roll out --all" })
            {
                page.Editor.PreviewProgram = wrong;
                page.Editor.RunProgram = "deploy";
                window.Click(Visible(window, "save"));
                Assert.StartsWith("Enter only the program", page.Editor.Problem);
            }

            page.Editor.PreviewProgram = shownFolder + "/roll out";
            page.Editor.RunProgram = shownFolder + "/roll out";
            window.Click(Visible(window, "save"));
            Assert.Equal(shownFolder + "/roll out", setup.Store.Saved.Targets.Single().Run!.Program);
            await widget.StopAsync(CancellationToken.None);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOME", before);
            // On Windows the home folder is the real one: only the folder of the test goes.
            Directory.Delete(OperatingSystem.IsWindows() ? tools : home, recursive: true);
        }
    });

    // A rollout is under way: either the second look before it, or the run program itself.
    private static async Task<(Setup Setup, RolloutWidget Widget, Window Settings, Task Run)> RemovingWhileItRunsAsync(
        string pending = FakePrograms.Deploy)
    {
        var setup = new Setup(Setup.Blog());
        var widget = await setup.StartAsync();
        await widget.Controller.PreviewAsync("blog");
        setup.Programs.Pending[pending] = new TaskCompletionSource<ProgramResult>();
        var run = widget.Controller.RunAsync("blog", widget.Controller.PreviewOf("blog")!);
        var window = Headless.Show(widget.SettingsPage.CreateView(), 640, 1600);
        window.Click(Visible(window, "remove"));
        return (setup, widget, window, run);
    }

    [Theory]
    [InlineData(FakePrograms.Deploy, Activity.Running)]
    [InlineData(FakePrograms.Preview, Activity.LookingAgain)]
    public Task RemovingARunningTarget_AsksFirst(string pending, Activity activity) => Headless.Run(async () =>
    {
        var (setup, widget, window, run) = await RemovingWhileItRunsAsync(pending);
        Assert.Single(setup.Store.Saved.Targets);
        Assert.Equal(activity, widget.Controller.ActivityOf("blog"));
        Assert.Equal("Team blog is rolling out. Remove it?", window.Classed<TextBlock>("removalQuestion").Text);

        // Clicking Remove again is no yes.
        window.Click(Visible(window, "remove"));
        Assert.Single(setup.Store.Saved.Targets);
        Assert.Equal(activity, widget.Controller.ActivityOf("blog"));

        window.Click(Visible(window, "keep"));
        Assert.False(Has(window, "confirmRemove"));
        Assert.Single(setup.Store.Saved.Targets);
        Assert.Equal(activity, widget.Controller.ActivityOf("blog"));
        Assert.False(run.IsCompleted);

        window.Click(Visible(window, "remove"));
        window.Click(Visible(window, "confirmRemove"));
        await Headless.Until(() => run.IsCompleted, "the end of the rollout");
        Assert.Empty(setup.Store.Saved.Targets);
        Assert.Empty(setup.Store.Saved.Runs);
        Assert.False(widget.Controller.IsAnyBusy);
        Assert.Equal(pending == FakePrograms.Deploy ? 1 : 0, setup.Programs.Count(FakePrograms.Deploy));
        Assert.False(Has(window, "confirmRemove"));
        Assert.False(Has(window, "remove"));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheQuestionAboutARemoval_IsTakenBackWhenTheRolloutEnds() => Headless.Run(async () =>
    {
        var (setup, widget, window, run) = await RemovingWhileItRunsAsync();
        Assert.True(Has(window, "confirmRemove"));

        setup.Programs.Pending[FakePrograms.Deploy].SetResult(FakePrograms.Printed("done", 1));
        await Headless.Until(() => run.IsCompleted, "the end of the rollout");

        // Nothing is removed unasked, and how it ended is kept.
        Assert.False(Has(window, "confirmRemove"));
        Assert.Single(setup.Store.Saved.Targets);
        Assert.Equal(RunOutcome.Failed, setup.Store.Saved.Runs["blog"].Outcome);

        window.Click(Visible(window, "remove"));
        Assert.Empty(setup.Store.Saved.Targets);
        await widget.StopAsync(CancellationToken.None);
    });
}
