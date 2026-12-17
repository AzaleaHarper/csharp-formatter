namespace Csf.Cli;

/// <summary>
/// The parsed command line: the CLI (<c>--check</c>, <c>--json</c>, the
/// <c>daemon</c> verbs, etc.).
/// </summary>
public sealed record CommandLineOptions(
    bool CheckOnly,
    string? DaemonAddWorkspace,
    string? DaemonLogPath,
    string? DaemonRemoveWorkspace,
    bool DaemonServer,
    bool DaemonStatus,
    bool DaemonStop,
    bool EmitJson,
    TimeSpan? IdleTimeout,
    int MaxSessions,
    bool NoDaemon,
    TimeSpan SessionIdle,
    bool ShowHelp,
    bool ShowTui,
    bool ShowVersion,
    string? Since,
    bool Staged,
    bool Stdin,
    IReadOnlyList<string> Paths,
    bool UseWorkspace,
    IReadOnlyList<string> WorkspaceRoots)
{
    public const string HelpText
        = """
        csf — opinionated C# formatter

        USAGE:
          csf [OPTIONS] <PATH>...     Format the given files/directories in place
          csf --check <PATH>...       Report what would change; write no source file
          csf --staged [PATH]         Format the .cs files staged in git under PATH
          csf --since <REV> [PATH]    Format the tracked .cs files changed since REV
          csf --stdin <PATH>          Format standard input as PATH; result on stdout
          csf tui                     Open the interactive dashboard

        OPTIONS:
          -c, --check        Write no source file; exit 1 if changes would be made
              --staged       Format only the .cs files staged in the git repository
                             that holds PATH (the current folder when none is given);
                             a staged file deleted from the working tree is skipped
              --since <REV>  Format only the tracked .cs files changed since REV, in
                             commits or in the working tree; untracked files are not
                             included
              --stdin        Read the source from standard input and format it as the
                             content of PATH, which chooses the project and the
                             .editorconfig and need not exist; the formatted source
                             goes to standard output, everything else to stderr.
                             With --check: print nothing; exit 1 if it would change
              --no-daemon    Format in-process instead of via the background server
              --no-workspace Format without loading projects: the file binds against
                             the BCL alone, at the newest C#; no reorder across
                             files, no unused-member removal
          -V, --version      Print the version and the build's commit, and exit
          -h, --help         Show this help

        TUI:
          csf tui            Open an interactive dashboard: a live session table
                             plus a JSON event log of operations, with vim-style
                             key bindings (j/k select, a add, d remove, r reload,
                             g/G top/bot, ? help, q quit).

        PATHS: files, directories (walked), or globs: * and ? within a name, ** across
               folders; a glob is a walk, with a walk's skips.
        """;

    /// <summary>
    /// Whether the run formats the files git reports changed (<c>--staged</c> or
    /// <c>--since</c>) rather than the paths named.
    /// </summary>
    public bool ChangedFilesMode
        => Staged
            || Since is not null;

    public static CommandLineOptions Parse(
        string[] args)
    {
        var checkOnly
            = false;

        string? daemonAddWorkspace
            = null;

        string? daemonLogPath
            = null;

        string? daemonRemoveWorkspace
            = null;

        var daemonServer
            = false;

        var daemonStatus
            = false;

        var daemonStop
            = false;

        var emitJson
            = false;

        TimeSpan? idleTimeout
            = null;

        var maxSessions
            = 16;

        var noDaemon
            = false;

        // Workspaces under the immortal daemon are the timed accessories: an
        // UNSPECIFIED --session-idle evicts a warm workspace after 1h of no format
        // activity. The composition root (Program.RunDaemonServerAsync) maps
        // TimeSpan.Zero → null (eviction disabled), so the escape hatch is the
        // explicit `--session-idle 0`; any other `--session-idle <dur>` overrides
        // the 1h default. The auto-spawned `csf daemon` passes no --session-idle and
        // therefore inherits 1h automatically.
        var sessionIdle
            = TimeSpan
                .FromHours(
                    1);

        var showHelp
            = false;

        var showTui
            = false;

        var showVersion
            = false;

        string? since
            = null;

        var staged
            = false;

        var stdin
            = false;

        var useWorkspace
            = true;

        List<string> paths
            = new();

        List<string> workspaceRoots
            = new();

        var argList
            = args
                .ToList();

        // Handle the 'daemon' subcommand as the first non-option argument. The
        // daemon is an implementation detail (auto-spawned to serve plain
        // `csf <path>`); the subcommand stays parseable for the auto-spawn target
        // and power users but is omitted from --help.
        if (argList.Count > 0
            && argList[0] == "daemon")
        {
            daemonServer
                = true;

            argList
                .RemoveAt(
                    0);
        }

        // `csf tui` is the sole entry point to the interactive dashboard. It
        // dispatches to the same TUI as before (which connects to / auto-spawns
        // the daemon); the old `csf daemon --tui` form is gone so there is exactly
        // one way to open it.
        if (argList.Count > 0
            && argList[0] == "tui")
        {
            showTui
                = true;

            argList
                .RemoveAt(
                    0);
        }

        for (
            var i = 0;
            i < argList.Count;
            i++)
        {
            var arg
                = argList[i];

            switch (arg)
            {
                case "--add-workspace":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--add-workspace");

                    var value
                        = TakeValue(
                            argList,
                            "--add-workspace",
                            ref i,
                            "a workspace root path");

                    daemonAddWorkspace
                        = value;

                    break;
                }
                case "--check":
                case "-c":
                {
                    checkOnly
                        = true;

                    break;
                }
                case "--help":
                case "-h":
                case "-?":
                {
                    showHelp
                        = true;

                    break;
                }
                case "--idle-timeout":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--idle-timeout");

                    var value
                        = TakeValue(
                            argList,
                            "--idle-timeout",
                            ref i,
                            "a value (e.g. 30s, 5m, 2h)");

                    idleTimeout
                        = ParseDuration(
                            "--idle-timeout",
                            value);

                    break;
                }
                case "--json":
                {
                    // --json gates tool-friendly output on the daemon admin verbs (--status,
                    // --add-workspace, --remove-workspace). A format run has no JSON output, so
                    // there the flag is refused rather than taken and ignored (audit CLI,
                    // 2026-12-13).
                    RequireDaemonMode(
                        daemonServer,
                        "--json");

                    emitJson
                        = true;

                    break;
                }
                case "--log":
                {
                    // Where the daemon writes its own lines instead of stderr. The auto-started
                    // daemon is given the file beside its socket (DaemonLogFile); a daemon
                    // started by hand speaks on stderr unless told otherwise.
                    RequireDaemonMode(
                        daemonServer,
                        "--log");

                    daemonLogPath
                        = TakeValue(
                            argList,
                            "--log",
                            ref i,
                            "a file path");

                    break;
                }
                case "--max-sessions":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--max-sessions");

                    var value
                        = TakeValue(
                            argList,
                            "--max-sessions",
                            ref i,
                            "a non-negative integer (0 = unbounded)");

                    maxSessions
                        = ParseMaxSessions(
                            value);

                    break;
                }
                case "--no-daemon":
                {
                    noDaemon
                        = true;

                    break;
                }
                case "--no-workspace":
                {
                    useWorkspace
                        = false;

                    break;
                }
                case "--remove-workspace":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--remove-workspace");

                    var value
                        = TakeValue(
                            argList,
                            "--remove-workspace",
                            ref i,
                            "a workspace root path");

                    daemonRemoveWorkspace
                        = value;

                    break;
                }
                case "--session-idle":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--session-idle");

                    var value
                        = TakeValue(
                            argList,
                            "--session-idle",
                            ref i,
                            "a value (e.g. 30s, 5m, 2h, or 0 to disable)");

                    // `--session-idle 0` is the escape hatch that DISABLES idle
                    // eviction (TimeSpan.Zero → null at the composition root), keeping
                    // a warm workspace immortal alongside the daemon. It bypasses
                    // ParseDuration, which rejects a unit-less zero for --idle-timeout
                    // (where 0 would trip the watchdog); here zero is a meaningful
                    // sentinel, not user error.
                    sessionIdle
                        = IsSessionIdleDisableToken(
                            value)
                            ? TimeSpan.Zero
                            : ParseDuration(
                                "--session-idle",
                                value);

                    break;
                }
                case "--since":
                {
                    since
                        = TakeValue(
                            argList,
                            "--since",
                            ref i,
                            "a git revision (e.g. main, HEAD~3, a commit)");

                    break;
                }
                case "--staged":
                {
                    staged
                        = true;

                    break;
                }
                case "--status":
                {
                    RequireDaemonMode(
                        daemonServer,
                        "--status");

                    daemonStatus
                        = true;

                    break;
                }
                case "--stdin":
                {
                    stdin
                        = true;

                    break;
                }
                case "--stop":
                {
                    // Hidden power-user verb
                    // (op:shutdown the running daemon); kept out of --help per the
                    // hidden daemon surface.
                    RequireDaemonMode(
                        daemonServer,
                        "--stop");

                    daemonStop
                        = true;

                    break;
                }
                case "--version":
                case "-V":
                {
                    showVersion
                        = true;

                    break;
                }
                case "--workspace":
                {
                    useWorkspace
                        = true;

                    // When used as `--workspace <root>` (in daemon mode), consume the
                    // next arg as a workspace root value and append it. Repeatable flag:
                    // each `--workspace` adds another root for pre-warm (#207 M1).
                    if (daemonServer
                        && HasNextValue(argList, i))
                    {
                        i++;

                        workspaceRoots
                            .Add(
                                argList[i]);
                    }

                    break;
                }
                default:
                {
                    if (arg.StartsWith('-'))
                    {
                        throw new ArgumentException(
                            $"Unknown option: {arg}");
                    }

                    paths
                        .Add(
                            arg);

                    break;
                }
            }
        }

        List<string> adminVerbs
            = [];

        if (daemonStatus)
        {
            adminVerbs
                .Add(
                    "--status");
        }

        if (daemonStop)
        {
            adminVerbs
                .Add(
                    "--stop");
        }

        if (daemonAddWorkspace is not null)
        {
            adminVerbs
                .Add(
                    "--add-workspace");
        }

        if (daemonRemoveWorkspace is not null)
        {
            adminVerbs
                .Add(
                    "--remove-workspace");
        }

        if (adminVerbs.Count > 1)
        {
            throw new ArgumentException(
                $"Admin verbs are mutually exclusive; got: {string
                    .Join(
                        ", ",
                        adminVerbs)}");
        }

        RequireOneSourceSelection(
            paths,
            since,
            staged,
            stdin);

        // The env opt-out composes with the flag: either one forces in-process
        // formatting. CI runners that can't always rewrite argv (and the test
        // suites) set CSF_NO_DAEMON=1 to keep one-shot invocations off the daemon.
        if (IsCsfNoDaemonEnvSet())
        {
            noDaemon
                = true;
        }

        return new CommandLineOptions(
            checkOnly,
            daemonAddWorkspace,
            daemonLogPath,
            daemonRemoveWorkspace,
            daemonServer,
            daemonStatus,
            daemonStop,
            emitJson,
            idleTimeout,
            maxSessions,
            noDaemon,
            sessionIdle,
            showHelp,
            showTui,
            showVersion,
            since,
            staged,
            stdin,
            paths,
            useWorkspace,
            workspaceRoots);
    }

    /// <summary>
    /// The 'daemon' subcommand is parsed off the front before the option loop runs, so
    /// <paramref name="daemonServer"/> is known by the time a daemon-only flag is met. Outside
    /// daemon mode such a flag would parse and be silently ignored, so it is refused by name.
    /// </summary>
    private static void RequireDaemonMode(
        bool daemonServer,
        string flag)
    {
        if (daemonServer)
        {
            return;
        }

        throw new ArgumentException(
            $"{flag} is only valid with the 'daemon' subcommand");
    }

    /// <summary>
    /// Takes <paramref name="flag"/>'s value from the next argument and moves
    /// <paramref name="index"/> past it. The end of the list, or another option where the
    /// value should be, is refused with what the flag <paramref name="requires"/>.
    /// </summary>
    private static string TakeValue(
        List<string> argList,
        string flag,
        ref int index,
        string requires)
    {
        if (!HasNextValue(
            argList,
            index))
        {
            throw new ArgumentException(
                $"Option {flag} requires {requires}");
        }

        index++;

        return argList[index];
    }

    private static bool HasNextValue(
        List<string> argList,
        int currentIndex)
        => currentIndex + 1 < argList.Count
            && !argList[currentIndex + 1]
                .StartsWith(
                    '-');

    /// <summary>
    /// Parses a duration like <c>30s</c>, <c>5m</c>, or <c>2h</c> into a <see cref="TimeSpan"/>.
    /// Throws <see cref="ArgumentException"/> when the value is missing a unit suffix or
    /// carries an unrecognised one. Kept strict so users get a clear error rather than a
    /// silent fallback to a default unit.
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

        // Reject zero as well as negative: TimeSpan.Zero would trigger the
        // daemon's watchdog on its first ~100ms tick, which is hostile UX
        // disguised as a valid duration.
        if (!double
                .TryParse(
                    numericPart,
                    System
                        .Globalization
                        .NumberStyles
                        .Float,
                    System
                        .Globalization
                        .CultureInfo
                        .InvariantCulture,
                    out var numericValue)
            || numericValue <= 0)
        {
            throw InvalidDuration(
                flagName,
                raw);
        }

        return unitChar switch
        {
            'h' =>
                TimeSpan
                    .FromHours(
                        numericValue),
            'm' =>
                TimeSpan
                    .FromMinutes(
                        numericValue),
            's' =>
                TimeSpan
                    .FromSeconds(
                        numericValue),
            _ => throw InvalidDuration(flagName, raw),
        };
    }

    private static ArgumentException InvalidDuration(
        string flagName,
        string raw)
        => new(
            $"Invalid {flagName} value: '{raw}'. Expected a number followed by s, m, or h (e.g. 30s, 5m, 2h).");

    /// <summary>
    /// Parses a non-negative integer cap for the multi-workspace session pool.
    /// <c>0</c> is accepted and signals "unbounded" to the pool ctor. Negative
    /// values, non-integers, and empty input throw with a clear actionable
    /// message — silently clamping would mask user error.
    /// </summary>
    private static int ParseMaxSessions(
        string raw)
    {
        if (!int
                .TryParse(
                    raw,
                    System
                        .Globalization
                        .NumberStyles
                        .Integer,
                    System
                        .Globalization
                        .CultureInfo
                        .InvariantCulture,
                    out var maxSessions)
            || maxSessions < 0)
        {
            throw InvalidMaxSessions(
                raw);
        }

        return maxSessions;
    }

    private static ArgumentException InvalidMaxSessions(
        string raw)
        => new(
            $"Invalid --max-sessions value: '{raw}'. Expected a non-negative integer (0 = unbounded).");

    // `--session-idle 0` (and the equivalent "0s"/"0m"/"0h") is the disable token:
    // it resolves to TimeSpan.Zero, which the composition root reads as "eviction
    // off" — keeping a warm workspace immortal alongside the daemon.
    private static bool IsSessionIdleDisableToken(
        string raw)
        => string
            .Equals(
                raw,
                "0",
                StringComparison.Ordinal)
            || string
                .Equals(
                    raw,
                    "0s",
                    StringComparison.Ordinal)
            || string
                .Equals(
                    raw,
                    "0m",
                    StringComparison.Ordinal)
            || string
                .Equals(
                    raw,
                    "0h",
                    StringComparison.Ordinal);

    /// <summary>
    /// <c>--staged</c>, <c>--since</c> and <c>--stdin</c> each choose what a run formats, so
    /// a command line takes one of them: the git modes narrow the one path they may be given
    /// to the files git reports, and <c>--stdin</c> needs exactly the path the input stands
    /// for.
    /// </summary>
    private static void RequireOneSourceSelection(
        List<string> paths,
        string? since,
        bool staged,
        bool stdin)
    {
        List<string> selections
            = [];

        if (since is not null)
        {
            selections
                .Add(
                    "--since");
        }

        if (staged)
        {
            selections
                .Add(
                    "--staged");
        }

        if (stdin)
        {
            selections
                .Add(
                    "--stdin");
        }

        if (selections.Count > 1)
        {
            throw new ArgumentException(
                $"{string.Join(", ", selections)} cannot be combined: each chooses what to format");
        }

        if (stdin
            && paths.Count != 1)
        {
            throw new ArgumentException(
                "--stdin takes exactly one path: the file the input stands for");
        }

        if (!(selections.Count == 1
            && !stdin
            && paths.Count > 1))
        {
            return;
        }

        throw new ArgumentException(
            $"{selections[0]} takes at most one path: the folder or file to keep to");
    }

    // CSF_NO_DAEMON is honored as a secondary opt-out so CI runners and test
    // harnesses that can't always rewrite argv can still force in-process
    // formatting. Empty / "0" / "false" are treated as unset; anything else is
    // truthy, matching the usual shell convention for an opt-in env switch.
    private static bool IsCsfNoDaemonEnvSet()
    {
        var csfNoDaemon
            = Environment
                .GetEnvironmentVariable(
                    "CSF_NO_DAEMON");

        if (string.IsNullOrEmpty(csfNoDaemon))
        {
            return false;
        }

        return !string
            .Equals(
                csfNoDaemon,
                "0",
                StringComparison.Ordinal)
            && !string
                .Equals(
                    csfNoDaemon,
                    "false",
                    StringComparison.OrdinalIgnoreCase);
    }
}
