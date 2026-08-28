namespace Csf.Cli;

/// <summary>
/// Plan 1 surface: just the args we need for end-to-end. Plan 6 expands to the full
/// CLI from spec § 9 (--workspace, --workspace-strict, --json, daemon, etc.).
/// </summary>
public sealed record CommandLineOptions(
    bool CheckOnly,
    bool ClearCache,
    string? DaemonAddWorkspace,
    string? DaemonRemoveWorkspace,
    bool DaemonServer,
    bool DaemonStatus,
    bool DaemonStop,
    bool EmitJson,
    TimeSpan? IdleTimeout,
    int MaxSessions,
    bool NoCache,
    bool NoDaemon,
    TimeSpan SessionIdle,
    bool ShowHelp,
    bool ShowTui,
    bool ShowVersion,
    IReadOnlyList<string> Paths,
    bool UseWorkspace,
    double VerifyRate,
    IReadOnlyList<string> WorkspaceRoots)
{
    public const string HelpText
        = """
        csf — opinionated C# formatter

        USAGE:
          csf [OPTIONS] <PATH>...     Format the given files/directories in place
          csf --check <PATH>...       Report what would change; write nothing
          csf tui                     Open the interactive dashboard

        OPTIONS:
          -c, --check        Don't write changes; exit 1 if changes would be made
              --no-daemon    Format in-process instead of via the background server
              --no-workspace Disable the semantic layer; semantic rewrites degrade
                             to warnings
              --no-cache     Disable the incremental format cache for this run
              --clear-cache  Delete each target repo's .csf-cache and exit
          -V, --version      Print version and exit
          -h, --help         Show this help

        TUI:
          csf tui            Open an interactive dashboard: a live session table
                             plus a JSON event log of operations, with vim-style
                             key bindings (j/k select, a add, d remove, r reload,
                             g/G top/bot, ? help, q quit).

        PATHS: files, directories (recursive), or globs.
        """;

    public static CommandLineOptions Parse(
        string[] args)
    {
        var checkOnly
            = false;

        var clearCache
            = false;

        string? daemonAddWorkspace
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

        var noCache
            = false;

        var noDaemon
            = false;

        // Workspaces under the immortal daemon are the timed accessories: an
        // UNSPECIFIED --session-idle evicts a warm workspace after 1h of no format
        // activity. The composition root (Program.RunDaemonServerAsync) maps
        // TimeSpan.Zero → null (eviction disabled), so the escape hatch is the
        // explicit `--session-idle 0`; any other `--session-idle <dur>` overrides
        // the 1h default. The auto-spawned `csf daemon` passes no --session-idle and
        // therefore inherits 1h automatically.
        var timeSpan
            = TimeSpan
                .FromHours(
                    1);

        var showHelp
            = false;

        var showTui
            = false;

        var showVersion
            = false;

        var useWorkspace
            = true;

        var verifyRate
            = 0.02;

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
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--add-workspace is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --add-workspace requires a workspace root path");
                    }

                    i++;

                    daemonAddWorkspace
                        = argList[i];

                    break;
                }
                case "--check":
                case "-c":
                {
                    checkOnly
                        = true;

                    break;
                }
                case "--clear-cache":
                {
                    clearCache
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
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --idle-timeout. Reject the flag outside daemon mode where it
                    // would otherwise parse and be silently ignored.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--idle-timeout is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --idle-timeout requires a value (e.g. 30s, 5m, 2h)");
                    }

                    i++;

                    idleTimeout
                        = ParseDuration(
                            "--idle-timeout",
                            argList[i]);

                    break;
                }
                case "--json":
                {
                    // --json gates tool-friendly output on csf daemon --status. It is
                    // accepted here in any mode (no daemon-only guard) so future one-shot
                    // callers can reuse it without a parser change; today only
                    // DaemonStatusCommand consumes it.
                    emitJson
                        = true;

                    break;
                }
                case "--max-sessions":
                {
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --max-sessions. Reject the flag outside daemon mode where it
                    // would otherwise parse and be silently ignored.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--max-sessions is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --max-sessions requires a non-negative integer (0 = unbounded)");
                    }

                    i++;

                    maxSessions
                        = ParseMaxSessions(
                            argList[i]);

                    break;
                }
                case "--no-cache":
                {
                    noCache
                        = true;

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
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--remove-workspace is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --remove-workspace requires a workspace root path");
                    }

                    i++;

                    daemonRemoveWorkspace
                        = argList[i];

                    break;
                }
                case "--session-idle":
                {
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --session-idle. Reject the flag outside daemon mode where it
                    // would otherwise parse and be silently ignored.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--session-idle is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --session-idle requires a value (e.g. 30s, 5m, 2h, or 0 to disable)");
                    }

                    i++;

                    // `--session-idle 0` is the escape hatch that DISABLES idle
                    // eviction (TimeSpan.Zero → null at the composition root), keeping
                    // a warm workspace immortal alongside the daemon. It bypasses
                    // ParseDuration, which rejects a unit-less zero for --idle-timeout
                    // (where 0 would trip the watchdog); here zero is a meaningful
                    // sentinel, not user error.
                    timeSpan
                        = IsSessionIdleDisableToken(
                            argList[i])
                            ? TimeSpan.Zero
                            : ParseDuration(
                                "--session-idle",
                                argList[i]);

                    break;
                }
                case "--status":
                {
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --status. Reject the flag outside daemon mode where it would
                    // otherwise parse and be silently ignored.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--status is only valid with the 'daemon' subcommand");
                    }

                    daemonStatus
                        = true;

                    break;
                }
                case "--stop":
                {
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --stop. Reject the flag outside daemon mode where it would
                    // otherwise parse and be silently ignored. Hidden power-user verb
                    // (op:shutdown the running daemon); kept out of --help per the
                    // hidden daemon surface.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--stop is only valid with the 'daemon' subcommand");
                    }

                    daemonStop
                        = true;

                    break;
                }
                case "--verify":
                {
                    // The 'daemon' subcommand is parsed off the front before this
                    // loop runs, so daemonServer is always known by the time we hit
                    // --verify. Reject the flag outside daemon mode where it would
                    // otherwise parse and be silently ignored.
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--verify is only valid with the 'daemon' subcommand");
                    }

                    if (!HasNextValue(
                        argList,
                        i))
                    {
                        throw new ArgumentException(
                            "Option --verify requires a rate value between 0 and 1 (e.g. 0.02, 0.5, 1.0)");
                    }

                    i++;

                    verifyRate
                        = ParseVerifyRate(
                            argList[i]);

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
                        && i + 1
                            < argList
                                .Count
                        && !argList[i + 1]
                            .StartsWith(
                                '-'))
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
            clearCache,
            daemonAddWorkspace,
            daemonRemoveWorkspace,
            daemonServer,
            daemonStatus,
            daemonStop,
            emitJson,
            idleTimeout,
            maxSessions,
            noCache,
            noDaemon,
            timeSpan,
            showHelp,
            showTui,
            showVersion,
            paths,
            useWorkspace,
            verifyRate,
            workspaceRoots);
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
    /// Parses a sampling rate in <c>[0, 1]</c>. Rejects negative, &gt;1,
    /// non-numeric, and empty.
    /// </summary>
    private static double ParseVerifyRate(
        string raw)
    {
        if (!double
                .TryParse(
                    raw,
                    System
                        .Globalization
                        .NumberStyles
                        .Float,
                    System
                        .Globalization
                        .CultureInfo
                        .InvariantCulture,
                    out var rate)
            || rate < 0.0
            || rate > 1.0)
        {
            throw InvalidVerifyRate(
                raw);
        }

        return rate;
    }

    private static ArgumentException InvalidVerifyRate(
        string raw)
        => new(
            $"Invalid --verify value: '{raw}'. Expected a number between 0 and 1 (e.g. 0.02, 0.5, 1.0).");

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
