using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media.Imaging;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;

namespace Meerkat.Plugins.Rollout.Tests;

/// <summary>
/// Pictures of the tab and the settings page with invented targets. They are made only when the environment
/// variable ROLLOUT_SHOTS names a folder for them.
/// </summary>
public class Screenshots
{
    // The width of the page in the panel at its usual and at its narrowest size.
    private const double Usual = 592;
    private const double Narrow = 432;

    private const string Pending =
        "ROLLOUT-PIN: 4f2a9c1e7b3d\n== Not yet on the server: 3 commits on main ==\n4f2a9c1 Add the news feed\n9b01d77 Fix the date in the footer\n"
        + "1c3e5a0 Merge: new about page (NOT to be deployed yet)\n\n== Files ==\n app/feed.py            | 84 +++++++++++++++++\n"
        + " templates/footer.html  |  2 +-\n templates/about.html   | 31 +++---\n 3 files changed, 104 insertions(+), 13 deletions(-)";

    private static readonly string? Folder = Environment.GetEnvironmentVariable("ROLLOUT_SHOTS");

    private static async Task<(Setup Setup, RolloutWidget Widget)> StartAsync()
    {
        var setup = new Setup(Setup.Blog(), Setup.Blog("docs", "Documentation site", machine: null));
        setup.Programs.Answers[FakePrograms.Preview] = () => FakePrograms.Printed(Pending);
        return (setup, await setup.StartAsync());
    }

    private static Window Page(Control content, double width)
    {
        var page = new Border { Padding = new(16, 12), Child = content };
        page[!Border.BackgroundProperty] = new DynamicResourceExtension("Overlay.SurfaceSolid");
        var window = new Window { Content = page, Width = width + 32, SizeToContent = SizeToContent.Height };
        window.Show();
        Headless.Settle();
        return window;
    }

    private static Window Tab(RolloutWidget widget, double width = Usual) =>
        Page(new StackPanel { Spacing = 12, Children = { widget.HeaderView, widget.View } }, width);

    private static void Save(Window window, string name, bool close = true)
    {
        Headless.Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Headless.Settle();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        frame.Save(Path.Combine(Folder!, name + ".png"), new PngBitmapEncoderOptions());
        if (close)
        {
            window.Close();
        }
    }

    private static Button First(Window window, string style) =>
        window.All<Button>().First(button => button.Classes.Contains(style) && button.IsEffectivelyVisible);

    [Fact]
    public Task Tab_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        foreach (var (suffix, width) in new[] { (string.Empty, Usual), ("-narrow", Narrow) })
        {
            var (_, widget) = await StartAsync();
            var window = Tab(widget, width);
            window.Click(First(window, "preview"));
            Save(window, "01-preview" + suffix, close: false);
            window.Click(First(window, "rollOut"));
            Save(window, "02-question" + suffix);
            await widget.StopAsync(CancellationToken.None);
        }

        foreach (var (name, result) in new[]
        {
            ("04-succeeded", FakePrograms.Printed("Updating 8ece9e8..4f2a9c1\nBuilding blog\nContainer blog  Started")),
            ("05-failed", FakePrograms.Printed("Updating 8ece9e8..4f2a9c1\nBuilding blog", 17, "ERROR: failed to solve: process did not complete successfully")),
        })
        {
            var (setup, widget) = await StartAsync();
            var window = Tab(widget);
            window.Click(First(window, "preview"));
            window.Click(First(window, "rollOut"));
            setup.Programs.Pending[FakePrograms.Deploy] = new TaskCompletionSource<ProgramResult>();
            window.Click(First(window, "confirm"));
            if (name == "04-succeeded")
            {
                Save(window, "03-running", close: false);
            }

            // The stand-in prints at the end what the program would have printed on the way.
            var log = widget.Controller.RunLogOf("blog")!;
            foreach (var line in (result.Output + "\n" + result.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                log.Add(line);
            }

            setup.Programs.Pending[FakePrograms.Deploy].SetResult(result);
            await Headless.Until(() => !widget.Controller.IsAnyBusy, "the end of the rollout");
            Save(window, name);
            await widget.StopAsync(CancellationToken.None);
        }

        var (changed, changing) = await StartAsync();
        var view = Tab(changing);
        view.Click(First(view, "preview"));
        view.Click(First(view, "rollOut"));
        changed.Programs.Answers[FakePrograms.Preview] = () => FakePrograms.Printed(Pending.Replace("3 commits", "4 commits")
            .Replace("4f2a9c1 Add", "77d0b12 Try out a new search box\n4f2a9c1 Add"));
        view.Click(First(view, "confirm"));
        Save(view, "06-changed-meanwhile");
        await changing.StopAsync(CancellationToken.None);

        var empty = await new Setup().StartAsync();
        Save(Tab(empty), "07-empty");
        await empty.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Settings_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        var (_, widget) = await StartAsync();
        var view = widget.SettingsPage.CreateView();
        view.VerticalAlignment = VerticalAlignment.Top;
        var window = Page(view, Usual);
        window.Click(First(window, "edit"));
        Save(window, "08-settings");
        await widget.StopAsync(CancellationToken.None);
    });
}
