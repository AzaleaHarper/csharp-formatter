using System.Diagnostics.CodeAnalysis;

namespace Csf.Cli;

/// <summary>
/// The parsed command line: the CLI (<c>--check</c>, <c>--json</c>, the
/// <c>daemon</c> verbs, etc.).
/// </summary>
public sealed record CommandLineOptions
{
    public const string HelpText
        = """
        csf — opinionated formatter for C# (.cs), Razor views (.cshtml) and project files

        USAGE:
          csf [OPTIONS] <PATH>...     Format the given files/directories in place
          csf --check <PATH>...       Report what would change; write no source file
          csf --staged [PATH]         Format the files staged in git under PATH
          csf --since <REV> [PATH]    Format the tracked files changed since REV
          csf --stdin <PATH>          Format standard input as PATH; result on stdout
          csf tui                     Open the interactive dashboard

        OPTIONS:
          -c, --check        Write no source file; exit 1 if changes would be made
              --diff         With --check: print the lines that would change, as a
                             unified diff on standard output; at most 200 lines of
                             it for a file and 2000 for the run, the rest counted
              --staged       Format only the files staged in the git repository
                             that holds PATH (the current folder when none is given);
                             a staged file deleted from the working tree is skipped
              --since <REV>  Format only the tracked files changed since REV, in
                             commits or in the working tree; untracked files are not
                             included
              --stdin        Read the source from standard input and format it as the
                             content of PATH, which chooses the project and the
                             .editorconfig and need not exist; the formatted source
                             goes to standard output, everything else to stderr.
                             With --check: print nothing; exit 1 if it would change
              --no-daemon    Format in-process instead of via the background server
              --no-workspace Format without loading projects: the file binds against
                             the BCL and the SDK's implicit usings, at the newest
                             C#; no reorder across files, no unused-member removal
          -V, --version      Print the version and the build's commit, and exit
          -h, --help         Show this help

        TUI:
          csf tui            Open an interactive dashboard: a live session table
                             plus a JSON event log of operations, with vim-style
                             key bindings (j/k select, a add, d remove, r reload,
                             g/G top/bot, ? help, q quit).

        PATHS: files, directories (walked), or globs: * and ? within a name, ** across
               folders; a glob is a walk, with a walk's skips.

        OUTPUT: a line for each file that changed (formatted: PATH; under --check
                would format: PATH) and a last line that counts them and the files
                csf refused (3 would change, 1 refused), on standard output; errors
                (error: PATH:LINE: ...) and warnings on stderr. A file is named
                the way the path that chose it was typed.

        EXIT:  0 done, or nothing would change; 1 a check found changes;
               2 a file was refused; 3 the arguments could not be used.
        """;

    /// <summary>
    /// Whether the run formats the files git reports changed (<c>--staged</c> or
    /// <c>--since</c>) rather than the paths named.
    /// </summary>
    public bool ChangedFilesMode
        => Staged || Since is not null;

    public bool CheckOnly { get; init; }

    public string? DaemonAddWorkspace { get; init; }

    /// <summary>
    /// Where the daemon writes its own lines instead of stderr. The auto-started daemon is
    /// given the file beside its socket (<see cref="DaemonLogFile"/>); a daemon started by
    /// hand speaks on stderr unless told otherwise.
    /// </summary>
    public string? DaemonLogPath { get; init; }

    public string? DaemonRemoveWorkspace { get; init; }

    public bool DaemonServer { get; init; }

    public bool DaemonStatus { get; init; }

    public bool DaemonStop { get; init; }

    public bool Diff { get; init; }

    public bool EmitJson { get; init; }

    public TimeSpan? IdleTimeout { get; init; }

    public int MaxSessions { get; init; }
        = 16;

    public bool NoDaemon { get; init; }

    public IReadOnlyList<string> Paths { get; init; }
        = [];

    /// <summary>
    /// The daemon itself runs until stopped; its warm workspaces are what idle out, after
    /// this time without a run. Zero turns the eviction off
    /// (<c>Program.ResolvePoolSessionIdle</c> reads it as none).
    /// </summary>
    public TimeSpan SessionIdle { get; init; }
        = TimeSpan.FromHours(1);

    public bool ShowHelp { get; init; }

    public bool ShowTui { get; init; }

    public bool ShowVersion { get; init; }

    public string? Since { get; init; }

    public bool Staged { get; init; }

    public bool Stdin { get; init; }

    public bool UseWorkspace { get; init; }
        = true;

    /// <summary>
    /// The folders whose sessions the daemon reserves: <c>--workspace &lt;root&gt;</c> is
    /// repeatable there.
    /// </summary>
    public IReadOnlyList<string> WorkspaceRoots { get; init; }
        = [];

    public static CommandLineOptions Parse(
        string[] args)
    {
        Arguments arguments
            = new(args);

        List<string> paths
            = [];

        // The daemon is spawned to serve plain `csf <path>`, so the subcommand is kept out of
        // --help.
        var daemonServer
            = arguments.TryTake("daemon");

        // `csf tui` is the one way to open the dashboard.
        var showTui
            = arguments.TryTake("tui");

        CommandLineOptions options
            = new()
            {
                DaemonServer = daemonServer,
                Paths = paths,
                ShowTui = showTui,
            };

        while (arguments.TryTakeNext(out var argument))
        {
            if (argument.StartsWith('-'))
            {
                options
                    = options.WithOption(
                        arguments,
                        argument);
            }
            else
            {
                paths.Add(argument);
            }
        }

        options.RequireOneAdminVerb();

        options.RequireOneSourceSelection();

        options.RequireCheckForDiff();

        // CSF_NO_DAEMON=1 keeps a run off the daemon where the arguments cannot be changed (a
        // CI runner, the test suites).
        return IsCsfNoDaemonEnvSet()
            ? options with
            {
                NoDaemon = true,
            }
            : options;
    }

    /// <summary>
    /// These options with <paramref name="flag"/> read, its value taken from
    /// <paramref name="arguments"/>.
    /// </summary>
    private CommandLineOptions WithOption(
        Arguments arguments,
        string flag)
        => flag switch
        {
            "--add-workspace" => RequireDaemonMode(flag) with
            {
                DaemonAddWorkspace
                    = arguments.TakeValue(
                        flag,
                        "a workspace root path"),
            },
            "--check" or "-c" => this with
            {
                CheckOnly = true,
            },
            "--diff" => this with
            {
                Diff = true,
            },
            "--help"
                or "-h"
                or "-?" => this with
                {
                    ShowHelp = true,
                },
            "--idle-timeout" => RequireDaemonMode(flag) with
            {
                IdleTimeout
                    = ParseDuration(
                        flag,
                        arguments.TakeValue(
                            flag,
                            "a value (e.g. 30s, 5m, 2h)")),
            },
            // A format run has no JSON output, so there the flag is refused rather than
            // taken and ignored.
            "--json" => RequireDaemonMode(flag) with
            {
                EmitJson = true,
            },
            "--log" => RequireDaemonMode(flag) with
            {
                DaemonLogPath
                    = arguments.TakeValue(
                        flag,
                        "a file path"),
            },
            "--max-sessions" => RequireDaemonMode(flag) with
            {
                MaxSessions
                    = ParseMaxSessions(
                        flag,
                        arguments.TakeValue(
                            flag,
                            "a non-negative integer (0 = unbounded)")),
            },
            "--no-daemon" => this with
            {
                NoDaemon = true,
            },
            "--no-workspace" => this with
            {
                UseWorkspace = false,
            },
            "--remove-workspace" => RequireDaemonMode(flag) with
            {
                DaemonRemoveWorkspace
                    = arguments.TakeValue(
                        flag,
                        "a workspace root path"),
            },
            "--session-idle" => RequireDaemonMode(flag) with
            {
                SessionIdle
                    = ParseSessionIdle(
                        flag,
                        arguments.TakeValue(
                            flag,
                            "a value (e.g. 30s, 5m, 2h, or 0 to disable)")),
            },
            "--since" => this with
            {
                Since
                    = arguments.TakeValue(
                        flag,
                        "a git revision (e.g. main, HEAD~3, a commit)"),
            },
            "--staged" => this with
            {
                Staged = true,
            },
            "--status" => RequireDaemonMode(flag) with
            {
                DaemonStatus = true,
            },
            "--stdin" => this with
            {
                Stdin = true,
            },
            "--stop" => RequireDaemonMode(flag) with
            {
                DaemonStop = true,
            },
            "--version" or "-V" => this with
            {
                ShowVersion = true,
            },
            "--workspace" => this with
            {
                UseWorkspace = true,
                WorkspaceRoots
                    = DaemonServer
                    && arguments.TryTakeValue(out var root)
                    ? [
                        ..WorkspaceRoots,
                        root,
                    ]
                    : WorkspaceRoots,
            },
            _ => throw new ArgumentException($"Unknown option: {flag}"),
        };

    /// <summary>
    /// These options, when the run is the 'daemon' subcommand. Outside it a daemon-only flag
    /// would parse and be silently ignored, so it is refused by name.
    /// </summary>
    private CommandLineOptions RequireDaemonMode(
        string flag)
        => DaemonServer
        ? this
        : throw new ArgumentException(
            $"{flag} is only valid with the 'daemon' subcommand");

    /// <summary>The session pool's cap; <c>0</c> means unbounded.</summary>
    private static int ParseMaxSessions(
        string flagName,
        string raw)
    {
        if (!int.TryParse(
            raw,
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,
            out var maxSessions)
            || maxSessions < 0)
        {
            throw new ArgumentException(
                $"Invalid {flagName} value: '{raw}'. Expected a non-negative integer (0 = unbounded).");
        }

        return maxSessions;
    }

    // `--session-idle 0` turns eviction off, so zero bypasses ParseDuration, which refuses it
    // for --idle-timeout (where it would trip the watchdog).
    private static TimeSpan ParseSessionIdle(
        string flagName,
        string raw)
        => raw is "0"
        or "0s"
        or "0m"
        or "0h"
        ? TimeSpan.Zero
        : ParseDuration(
            flagName,
            raw);

    /// <summary>
    /// A duration such as <c>30s</c>, <c>5m</c> or <c>2h</c>; a value without a unit is
    /// refused rather than given a default one.
    /// </summary>
    private static TimeSpan ParseDuration(
        string flagName,
        string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            throw InvalidDuration(
                flagName,
                raw);
        }

        var unitChar
            = raw[^1];

        var numericPart
            = raw[..^1];

        // Zero too: the daemon's watchdog would fire on its first tick.
        if (!double.TryParse(
            numericPart,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var numericValue)
            || numericValue <= 0)
        {
            throw InvalidDuration(
                flagName,
                raw);
        }

        return unitChar switch
        {
            'h' => TimeSpan.FromHours(numericValue),
            'm' => TimeSpan.FromMinutes(numericValue),
            's' => TimeSpan.FromSeconds(numericValue),
            _ => throw InvalidDuration(
                flagName,
                raw),
        };
    }

    private static ArgumentException InvalidDuration(
        string flagName,
        string raw)
        => new(
            $"Invalid {flagName} value: '{raw}'. Expected a number followed by s, m, or h (e.g. 30s, 5m, 2h).");

    private void RequireOneAdminVerb()
    {
        var adminVerbs
            = Given(
                [
                    ("--status",
                     DaemonStatus),
                    ("--stop",
                     DaemonStop),
                    ("--add-workspace",
                     DaemonAddWorkspace is not null),
                    ("--remove-workspace",
                     DaemonRemoveWorkspace is not null),
                ]);

        if (!(adminVerbs.Count > 1))
        {
            return;
        }

        throw new ArgumentException(
            $"Admin verbs are mutually exclusive; got: {string.Join(
                ", ",
                adminVerbs)}");
    }

    /// <summary>
    /// <c>--staged</c>, <c>--since</c> and <c>--stdin</c> each choose what a run formats, so
    /// a command line takes one of them: the git modes narrow the one path they may be given
    /// to the files git reports, and <c>--stdin</c> needs exactly the path the input stands
    /// for.
    /// </summary>
    private void RequireOneSourceSelection()
    {
        var selections
            = Given(
                [
                    ("--since",
                     Since is not null),
                    ("--staged",
                     Staged),
                    ("--stdin",
                     Stdin),
                ]);

        if (selections.Count > 1)
        {
            throw new ArgumentException(
                $"{string.Join(", ", selections)} cannot be combined: each chooses what to format");
        }

        if (Stdin
            && Paths.Count != 1)
        {
            throw new ArgumentException(
                "--stdin takes exactly one path: the file the input stands for");
        }

        if (!(ChangedFilesMode
            && Paths.Count > 1))
        {
            return;
        }

        throw new ArgumentException(
            $"{selections[0]} takes at most one path: the folder or file to keep to");
    }

    private static List<string> Given(
        ReadOnlySpan<(string Flag, bool IsGiven)> flags)
    {
        List<string> given
            = [];

        foreach (var (flag, isGiven) in flags)
        {
            if (isGiven)
            {
                given.Add(flag);
            }
        }

        return given;
    }

    /// <summary>
    /// The diff is what a check would change. A run that formats writes the files, so a diff
    /// asked of one is refused rather than taken as a check or printed beside the writes.
    /// </summary>
    private void RequireCheckForDiff()
    {
        if (!(Diff && !CheckOnly))
        {
            return;
        }

        throw new ArgumentException(
            "--diff needs --check: it prints what a check would change, and a run without --check writes the files");
    }

    // Empty, "0" and "false" read as unset, as a shell switch usually does.
    private static bool IsCsfNoDaemonEnvSet()
    {
        var csfNoDaemon
            = Environment.GetEnvironmentVariable("CSF_NO_DAEMON");

        if (string.IsNullOrEmpty(csfNoDaemon))
        {
            return false;
        }

        return !string.Equals(
            csfNoDaemon,
            "0",
            StringComparison.Ordinal)
            && !string.Equals(
                csfNoDaemon,
                "false",
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The arguments still to be read, front to back.
    /// </summary>
    private sealed class Arguments
    {
        private readonly IReadOnlyList<string> _arguments;

        private int _next;

        public Arguments(
            IReadOnlyList<string> arguments)
        {
            _arguments
                = arguments;
        }

        /// <summary>
        /// Takes <paramref name="flag"/>'s value. The end of the list, or another option where
        /// the value should be, is refused with what the flag <paramref name="requires"/>.
        /// </summary>
        public string TakeValue(
            string flag,
            string requires)
            => TryTakeValue(out var value)
            ? value
            : throw new ArgumentException($"Option {flag} requires {requires}");

        public bool TryTake(
            string word)
        {
            if (_next == _arguments.Count
                || _arguments[_next] != word)
            {
                return false;
            }

            _next++;

            return true;
        }

        public bool TryTakeNext(
            [NotNullWhen(true)] out string? argument)
        {
            argument
                = _next < _arguments.Count
                ? _arguments[_next++]
                : null;

            return argument is not null;
        }

        /// <summary>
        /// Takes the next argument unless it is another option.
        /// </summary>
        public bool TryTakeValue(
            [NotNullWhen(true)] out string? value)
        {
            value
                = null;

            return _next < _arguments.Count
                && !_arguments[_next].StartsWith('-')
                && TryTakeNext(out value);
        }
    }
}
