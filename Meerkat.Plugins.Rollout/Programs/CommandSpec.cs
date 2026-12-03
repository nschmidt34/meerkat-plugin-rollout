using System.Text.Json.Serialization;

namespace Meerkat.Plugins.Rollout.Programs;

/// <summary>A program and its arguments as the user entered them. It is never handed to a shell.</summary>
public sealed class CommandSpec
{
    public string Program { get; set; } = string.Empty;

    public List<string> Arguments { get; set; } = [];

    [JsonIgnore]
    public bool IsSet => !string.IsNullOrWhiteSpace(Program);

    /// <summary>For reading only: arguments with blanks or quotes are put in quotes.</summary>
    [JsonIgnore]
    public string Text => string.Join(' ', new[] { Program }.Concat(Arguments).Select(Quoted));

    /// <summary>One argument per line, as the settings show them.</summary>
    [JsonIgnore]
    public string ArgumentLines => string.Join('\n', Arguments);

    public static CommandSpec From(string program, string argumentLines) => new()
    {
        Program = program.Trim(),
        Arguments = [.. argumentLines.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !string.IsNullOrWhiteSpace(line))],
    };

    private static string Quoted(string part) =>
        part.Length > 0 && !part.Any(character => char.IsWhiteSpace(character) || character is '"' or '\'')
            ? part
            : "\"" + part.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
