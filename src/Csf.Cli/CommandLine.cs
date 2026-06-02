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
    bool DaemonTui,
    bool EmitJson,
    TimeSpan? IdleTimeout,
    int MaxSessions,
    bool NoCache,
    bool NoDaemon,
    TimeSpan SessionIdle,
    bool ShowHelp,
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
          csf [OPTIONS] [PATHS...]
          csf daemon [--workspace <root>] [--idle-timeout <duration>] [--max-sessions <n>] [--session-idle <duration>] [--verify <rate>]
          csf daemon --add-workspace <root> [--json]
          csf daemon --remove-workspace <root> [--json]
          csf daemon --status [--json]
          csf daemon --tui

        OPTIONS:
          -c, --check       Don't write changes; exit 1 if changes would be made
              --no-daemon   Format in-process instead of via the daemon (the daemon is the default)
              --workspace   Enable semantic rewrites via a per-file SemanticModel (default)
              --no-workspace  Disable the semantic layer; semantic rewrites degrade to warnings
              --no-cache    Disable the incremental format cache for this run
              --clear-cache Delete each target repo's .csf-cache and exit
          -V, --version     Print version and exit
          -h, --help        Show this help

        SUBCOMMANDS:
          daemon            Start the daemon server (binds a per-workspace Unix socket).
                            Use  csf daemon --workspace <root>  to pre-warm a workspace.
                            Repeatable: pass --workspace multiple times to pre-warm several
                            workspaces at startup. Requests for workspaces not pre-warmed
                            still work — they lazy-load on first use.
                            Use  csf daemon --idle-timeout <duration>  to auto-shut-down after
                            <duration> of inactivity. Duration is a number followed by s/m/h
                            (e.g. 30s, 5m, 2h).
                            Use  csf daemon --max-sessions <n>  to cap the multi-workspace
                            session pool at <n> entries (LRU evicts the least-recently-used
                            idle session when the cap is exceeded). 0 = unbounded. Default 16.
                            Use  csf daemon --session-idle <duration>  to evict idle warm
                            workspace sessions from the pool after <duration> of inactivity
                            (per-session, distinct from --idle-timeout's process-wide
                            shutdown). Duration is a number followed by s/m/h (e.g. 30s, 5m,
                            2h). Default disabled (sessions live until LRU or shutdown).
                            Use  csf daemon --status  to print a table of warm sessions to
                            stdout (workspace, loadedAt, files, leases, marked-for-eviction).
                            Pair with  --json  to emit the raw protocol response for tooling.
                            Use  csf daemon --verify <rate>  to sample <rate> (0-1) of
                            requests through a second cacheless format pass, asserting
                            byte-equality. Default 0.02 (2% sampling). 0 disables;
                            1.0 verifies every request (CI / soak mode). Mismatches are
                            logged to stderr and to ${XDG_STATE_HOME:-~/.local/state}/csf/verify-mismatches.log.
                            Use  csf daemon --add-workspace <root>  to eagerly pre-warm
                            a new workspace into the pool. The server loads the workspace
                            synchronously and the response carries the loaded session info
                            (loadedAt, trackedFileCount). Idempotent: re-adding an already
                            warm workspace returns its existing state without reloading.
                            Pair with  --json  for tool integrations.
                            Use  csf daemon --remove-workspace <root>  to evict a warm
                            workspace from the pool. If no requests are in flight, removal
                            is immediate. If active leases exist, the entry is marked for
                            eviction and disposed when the last lease releases — the
                            response indicates  deferred: true . Idempotent on absent
                            workspaces (returns ok with no affected sessions).
                            Use  csf daemon --tui  to open an interactive dashboard
                            of the running daemon: a live session table (auto-refreshes
                            every second) plus a JSON event log of operations, with
                            vim-style key bindings (j/k select, a add, d remove, r
                            reload, g/G top/bot, ? help, q quit).

        PATHS: files, directories (recursive), or globs.

        Plan 1 scope: empty C# files only. More language features in subsequent plans.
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

        var daemonTui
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

        var sessionIdle
            = TimeSpan.Zero;

        var showHelp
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

        // Handle the 'daemon' subcommand as the first non-option argument.
        if (argList.Count > 0
            && argList[0] == "daemon")
        {
            daemonServer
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
                            "Option --session-idle requires a value (e.g. 30s, 5m, 2h)");
                    }

                    i++;

                    sessionIdle
                        = ParseDuration(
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
                case "--tui":
                {
                    if (!daemonServer)
                    {
                        throw new ArgumentException(
                            "--tui is only valid with the 'daemon' subcommand");
                    }

                    daemonTui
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
                        && i + 1 < argList.Count
                        && !argList[i + 1].StartsWith('-'))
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

        if (daemonTui)
        {
            adminVerbs
                .Add(
                    "--tui");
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
                $"Admin verbs are mutually exclusive; got: {string.Join(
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
            daemonTui,
            emitJson,
            idleTimeout,
            maxSessions,
            noCache,
            noDaemon,
            sessionIdle,
            showHelp,
            showVersion,
            paths,
            useWorkspace,
            verifyRate,
            workspaceRoots);
    }

    // CSF_NO_DAEMON is honored as a secondary opt-out so CI runners and test
    // harnesses that can't always rewrite argv can still force in-process
    // formatting. Empty / "0" / "false" are treated as unset; anything else is
    // truthy, matching the usual shell convention for an opt-in env switch.
    private static bool IsCsfNoDaemonEnvSet()
    {
        var csfNoDaemon
            = Environment.GetEnvironmentVariable(
                "CSF_NO_DAEMON");

        if (string.IsNullOrEmpty(csfNoDaemon))
        {
            return false;
        }

        return !string.Equals(csfNoDaemon, "0", StringComparison.Ordinal) && !string.Equals(csfNoDaemon, "false", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasNextValue(
        List<string> argList,
        int currentIndex)
        => currentIndex + 1 < argList.Count
            && !argList[currentIndex + 1]
                .StartsWith(
                    '-');

    private static ArgumentException InvalidDuration(
        string flagName,
        string raw)
        => new(
            $"Invalid {flagName} value: '{raw}'. Expected a number followed by s, m, or h (e.g. 30s, 5m, 2h).");

    private static ArgumentException InvalidMaxSessions(
        string raw)
        => new(
            $"Invalid --max-sessions value: '{raw}'. Expected a non-negative integer (0 = unbounded).");

    private static ArgumentException InvalidVerifyRate(
        string raw)
        => new(
            $"Invalid --verify value: '{raw}'. Expected a number between 0 and 1 (e.g. 0.02, 0.5, 1.0).");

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
        if (!double.TryParse(numericPart, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var numericValue)
            || numericValue <= 0)
        {
            throw InvalidDuration(
                flagName,
                raw);
        }

        return unitChar switch
        {
            'h' => TimeSpan.FromHours(
                numericValue),
            'm' => TimeSpan.FromMinutes(
                numericValue),
            's' => TimeSpan.FromSeconds(
                numericValue),
            _ => throw InvalidDuration(flagName, raw),
        };
    }

    /// <summary>
    /// Parses a non-negative integer cap for the multi-workspace session pool.
    /// <c>0</c> is accepted and signals "unbounded" to the pool ctor. Negative
    /// values, non-integers, and empty input throw with a clear actionable
    /// message — silently clamping would mask user error.
    /// </summary>
    private static int ParseMaxSessions(
        string raw)
    {
        if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var maxSessions)
            || maxSessions < 0)
        {
            throw InvalidMaxSessions(
                raw);
        }

        return maxSessions;
    }

    /// <summary>
    /// Parses a sampling rate in <c>[0, 1]</c>. Rejects negative, &gt;1,
    /// non-numeric, and empty.
    /// </summary>
    private static double ParseVerifyRate(
        string raw)
    {
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rate)
            || rate < 0.0
            || rate > 1.0)
        {
            throw InvalidVerifyRate(
                raw);
        }

        return rate;
    }
}
