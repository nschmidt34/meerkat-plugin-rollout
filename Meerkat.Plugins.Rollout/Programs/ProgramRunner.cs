using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.Rollout.Programs;

public enum ProgramEnd
{
    /// <summary>The program ended by itself; its exit code says how.</summary>
    Exited,
    TimedOut,
    Cancelled,

    /// <summary>Nothing ran.</summary>
    NotStarted,
}

public sealed record ProgramRequest(CommandSpec Command, TimeSpan Timeout)
{
    /// <summary>Environment variables to set, or to remove where the value is null.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();
}

/// <param name="Output">What was printed to standard output.</param>
/// <param name="Error">What was printed to standard error.</param>
/// <param name="Problem">Why nothing ran.</param>
/// <param name="IsOutputIncomplete">Lines were dropped, or could not be read to the end.</param>
public sealed record ProgramResult(
    ProgramEnd End,
    int ExitCode,
    string Output,
    string Error,
    string? Problem = null,
    bool IsOutputIncomplete = false)
{
    public bool Succeeded => End == ProgramEnd.Exited && ExitCode == 0;
}

/// <summary>Runs programs, never through a shell: every argument arrives as it is.</summary>
public interface IProgramRunner
{
    /// <summary>Runs a program to its end. Does not throw; the result says what happened.</summary>
    /// <param name="log">Receives the lines of both streams while the program runs.</param>
    Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log, CancellationToken cancellationToken);
}

public sealed partial class ProgramRunner : IProgramRunner
{
    private const int MaxLineLength = 4000;

    /// <summary>
    /// How long the output is read after the program ended. Something it started and left behind, such as
    /// a shared SSH connection, may keep the pipes open for much longer.
    /// </summary>
    internal TimeSpan DrainTimeout { get; init; } = TimeSpan.FromSeconds(3);

    public Task<ProgramResult> RunAsync(ProgramRequest request, OutputLog? log, CancellationToken cancellationToken) =>
        Task.Run(() => RunCoreAsync(request, log, cancellationToken), CancellationToken.None);

    /// <summary>The file to start: a full path, "~/…", or a name that is looked up in the folders of PATH only.</summary>
    internal static string? Find(string program, string? searchPath, string home)
    {
        var name = ExpandHome(program.Trim(), home);
        if (HasFolder(name))
        {
            return Path.IsPathFullyQualified(name) ? Executable(name) : null;
        }

        return (searchPath ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Executable(Path.Combine(folder, name)))
            .FirstOrDefault(file => file is not null);
    }

    internal static string ExpandHome(string path, string home) =>
        path.StartsWith("~/", StringComparison.Ordinal) || (OperatingSystem.IsWindows() && path.StartsWith("~\\", StringComparison.Ordinal))
            ? Path.Combine(home, path[2..])
            : path;

    /// <summary>Is there a file for this program, with the ending of a program on Windows left out?</summary>
    internal static bool FileExists(string program, string home)
    {
        var file = ExpandHome(program, home);
        return File.Exists(file) || (OperatingSystem.IsWindows() && WindowsProgramEndings.Any(ending => File.Exists(file + ending)));
    }

    // On Windows a backslash is a separator too; on Linux it is a letter of a name.
    private static bool HasFolder(string name) =>
        name.Contains('/', StringComparison.Ordinal) || (OperatingSystem.IsWindows() && name.Contains('\\', StringComparison.Ordinal));

    /// <summary>
    /// The file itself, or on Windows the same name with the ending of a program. Only programs, as
    /// "script.cmd" is started by cmd.exe, which reads the arguments once more: that is a shell.
    /// </summary>
    private static string? Executable(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            return IsExecutable(file) ? file : null;
        }

        if (IsWindowsProgram(file) && File.Exists(file))
        {
            return file;
        }

        // The shell of Windows does the same: "tool.v2" is looked for as "tool.v2.exe".
        return WindowsProgramEndings.Select(ending => file + ending).FirstOrDefault(File.Exists);
    }

    private static readonly string[] WindowsProgramEndings = [".exe", ".com"];

    private static bool IsWindowsProgram(string file) =>
        WindowsProgramEndings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    private static bool IsExecutable(string file) =>
        File.Exists(file)
        && (OperatingSystem.IsWindows()
            || (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    [GeneratedRegex(@"\x1B(\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(\x07|\x1B\\)|[@-_])")]
    private static partial Regex EscapeSequences();

    private async Task<ProgramResult> RunCoreAsync(ProgramRequest request, OutputLog? log, CancellationToken cancellationToken)
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        Process process;
        try
        {
            if (Find(request.Command.Program, System.Environment.GetEnvironmentVariable("PATH"), home) is not { } file)
            {
                return NotStarted($"There is no program \"{request.Command.Program}\" that can be run.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new ProgramResult(ProgramEnd.Cancelled, -1, string.Empty, string.Empty);
            }

            var start = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = home,
            };
            foreach (var argument in request.Command.Arguments)
            {
                start.ArgumentList.Add(argument);
            }

            foreach (var (name, value) in request.Environment)
            {
                if (value is null)
                {
                    start.Environment.Remove(name);
                }
                else
                {
                    start.Environment[name] = value;
                }
            }

            process = new Process { StartInfo = start };
            process.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return NotStarted($"\"{request.Command.Program}\" could not be started: {exception.Message}");
        }

        using (process)
        {
            // A program that asks something gets no answer instead of waiting for one.
            process.StandardInput.Close();
            var output = new OutputLog();
            var error = new OutputLog();
            var reading = Task.WhenAll(ReadAsync(process.StandardOutput, output, log), ReadAsync(process.StandardError, error, log));

            var end = ProgramEnd.Exited;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                limit.CancelAfter(request.Timeout);
                try
                {
                    await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    end = cancellationToken.IsCancellationRequested ? ProgramEnd.Cancelled : ProgramEnd.TimedOut;
                    Kill(process);
                }
            }

            var isDrained = await Task.WhenAny(reading, Task.Delay(DrainTimeout, CancellationToken.None)).ConfigureAwait(false) == reading;
            var exitCode = end == ProgramEnd.Exited ? process.ExitCode : -1;
            return new ProgramResult(end, exitCode, output.Text, error.Text, null, !isDrained || output.IsTruncated || (log?.IsTruncated ?? false));
        }
    }

    private static ProgramResult NotStarted(string problem) => new(ProgramEnd.NotStarted, -1, string.Empty, string.Empty, problem);

    // Line by line, but without letting one endless line grow without limit. A carriage return alone
    // overwrites the line, as progress bars do.
    private static async Task ReadAsync(StreamReader reader, OutputLog own, OutputLog? shared)
    {
        var line = new StringBuilder();
        var buffer = new char[4096];
        var isReturned = false;

        void Flush()
        {
            var text = EscapeSequences().Replace(line.ToString(), string.Empty);
            line.Clear();
            own.Add(text);
            shared?.Add(text);
        }

        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                foreach (var character in buffer.AsSpan(0, read).ToArray())
                {
                    if (character == '\n')
                    {
                        isReturned = false;
                        Flush();
                        continue;
                    }

                    if (character == '\r')
                    {
                        isReturned = true;
                        continue;
                    }

                    if (isReturned)
                    {
                        isReturned = false;
                        line.Clear();
                    }

                    line.Append(character);
                    if (line.Length >= MaxLineLength)
                    {
                        Flush();
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The pipe was closed under the reader.
        }

        if (line.Length > 0)
        {
            Flush();
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(5));
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It ended in the meantime.
        }
    }
}
