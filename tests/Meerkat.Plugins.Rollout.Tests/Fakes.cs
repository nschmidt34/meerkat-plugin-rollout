using System.Text.Json;
using Meerkat.Abstractions;
using Meerkat.Plugins.Rollout.Programs;
using Meerkat.Plugins.Rollout.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Rollout.Tests;

internal sealed class FakeOverlay : IOverlayCommands
{
    public int SettingsOpened { get; private set; }

    public int MachinesOpened { get; private set; }

    public List<string> Shown { get; } = [];

    public void OpenSettings() => SettingsOpened++;

    public void OpenUrl(Uri url)
    {
    }

    public void OpenMachines() => MachinesOpened++;

    public void ShowWidget(string widgetId) => Shown.Add(widgetId);
}

/// <summary>Keeps settings as text, as Meerkat does, so that only what survives that comes back.</summary>
internal sealed class FakeStore : IWidgetSettingsStore, IWidgetSecretStore
{
    private readonly Dictionary<string, string> _settings = [];

    public event EventHandler? Reloaded;

    public T Load<T>(string widgetId)
        where T : class, new() => _settings.TryGetValue(widgetId, out var json) ? JsonSerializer.Deserialize<T>(json)! : new T();

    public void Save<T>(string widgetId, T settings)
        where T : class => _settings[widgetId] = JsonSerializer.Serialize(settings);

    public RolloutSettings Saved => Load<RolloutSettings>(RolloutWidget.WidgetId);

    public void EditFile(RolloutSettings settings)
    {
        _settings[RolloutWidget.WidgetId] = JsonSerializer.Serialize(settings);
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    public string? Read(string key) => null;

    public void Write(string key, string secret)
    {
    }

    public void Delete(string key)
    {
    }
}

internal sealed class FakeTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan span) => Now += span;
}

/// <summary>Stands in for every program. Nothing is ever started: what would be is written down.</summary>
internal sealed class FakePrograms : IProgramRunner
{
    public const string Preview = "show-pending";
    public const string Deploy = "deploy";

    public const string Commits = "ROLLOUT-PIN: 4f2a9c1\n3 commits are not deployed yet:\n4f2a9c1 Add the news feed\n9b01d77 Fix the date in the footer\n1c3e5a0 Update the translations";

    public List<ProgramRequest> Started { get; } = [];

    /// <summary>What a program answers, by its name.</summary>
    public Dictionary<string, Func<ProgramResult>> Answers { get; } = new()
    {
        [Preview] = () => Printed(Commits),
        [Deploy] = () => Printed("pulling\nbuilding\nstarting\ndone"),
    };

    /// <summary>A program named here runs until its answer is set, or it is cancelled.</summary>
    public Dictionary<string, TaskCompletionSource<ProgramResult>> Pending { get; } = [];

    public int Count(string program) => Started.Count(request => request.Command.Program == program);

    public static ProgramResult Printed(string output, int exitCode = 0, string error = "", bool isIncomplete = false) =>
        new(ProgramEnd.Exited, exitCode, output, error, null, isIncomplete);

    public async Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log, CancellationToken cancellationToken)
    {
        Started.Add(request);
        var name = request.Command.Program;
        if (Pending.TryGetValue(name, out var pending))
        {
            log?.Add($"{name} started");
            try
            {
                return await pending.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new ProgramResult(ProgramEnd.Cancelled, -1, string.Empty, string.Empty);
            }
        }

        var result = Answers.TryGetValue(name, out var answer)
            ? answer()
            : new ProgramResult(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, $"There is no program \"{name}\" that can be run.");
        foreach (var line in (result.Output + "\n" + result.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            log?.Add(line);
        }

        return result;
    }
}

internal sealed class Setup
{
    public static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    public Setup(params RolloutTarget[] targets)
    {
        Machines = new MachineRegistry(Store, Store);
        Machines.Save(new SshMachine { Id = "web", Name = "web-server", Address = "192.0.2.10" });
        Store.Save(RolloutWidget.WidgetId, new RolloutSettings { Targets = [.. targets] });
    }

    public FakeOverlay Overlay { get; } = new();

    public FakeStore Store { get; } = new();

    public FakeTime Time { get; } = new(Start);

    public FakePrograms Programs { get; } = new();

    public MachineRegistry Machines { get; }

    public static RolloutTarget Blog(string id = "blog", string name = "Team blog", string? machine = "web") => new()
    {
        Id = id,
        Name = name,
        MachineId = machine,
        Preview = new CommandSpec { Program = FakePrograms.Preview },
        Run = new CommandSpec { Program = FakePrograms.Deploy, Arguments = ["--service", "blog"] },
    };

    public void Change(Action<RolloutSettings> change)
    {
        var settings = Store.Saved;
        change(settings);
        Store.EditFile(settings);
    }

    public async Task<RolloutWidget> StartAsync()
    {
        var widget = new RolloutWidget(Store, Overlay, Machines, new RolloutEnvironment(Programs, Time));
        await widget.StartAsync(CancellationToken.None);
        return widget;
    }
}
