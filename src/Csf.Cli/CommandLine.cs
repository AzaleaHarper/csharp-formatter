namespace Csf.Cli;

/// <summary>
/// Plan 1 surface: just the args we need for end-to-end. Plan 6 expands to the full
/// CLI from spec § 9 (--workspace, --workspace-strict, --json, daemon, etc.).
/// </summary>
public sealed record CommandLineOptions(
    bool CheckOnly,
    bool ClearCache,
    bool Daemon,
    bool DaemonServer,
    TimeSpan? IdleTimeout,
    bool NoCache,
    bool ShowHelp,
    bool ShowVersion,
    IReadOnlyList<string> Paths,
    bool UseWorkspace,
    string? WorkspaceRoot)
{
    public const string HelpText
        = """
        csf — opinionated C# formatter

        USAGE:
          csf [OPTIONS] [PATHS...]
          csf daemon [--workspace <root>] [--idle-timeout <duration>]

        OPTIONS:
          -c, --check       Don't write changes; exit 1 if changes would be made
              --daemon      Format via the daemon (connect to a running csf daemon)
              --workspace   Enable semantic rewrites via a per-file SemanticModel (default)
              --no-workspace  Disable the semantic layer; semantic rewrites degrade to warnings
              --no-cache    Disable the incremental format cache for this run
              --clear-cache Delete each target repo's .csf-cache and exit
          -V, --version     Print version and exit
          -h, --help        Show this help

        SUBCOMMANDS:
          daemon            Start the daemon server (binds a per-workspace Unix socket).
                            Use  csf daemon --workspace <root>  to specify the workspace root.
                            Use  csf daemon --idle-timeout <duration>  to auto-shut-down after
                            <duration> of inactivity. Duration is a number followed by s/m/h
                            (e.g. 30s, 5m, 2h).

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

        var daemon
            = false;

        var daemonServer
            = false;

        TimeSpan? idleTimeout
            = null;

        var noCache
            = false;

        var showHelp
            = false;

        var showVersion
            = false;

        var useWorkspace
            = true;

        List<string> paths
            = new();

        string? workspaceRoot
            = null;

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
                case "--daemon":
                {
                    daemon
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
                            argList[i]);

                    break;
                }
                case "--no-cache":
                {
                    noCache
                        = true;

                    break;
                }
                case "--no-workspace":
                {
                    useWorkspace
                        = false;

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
                    // next arg as the workspace root value.
                    if (daemonServer
                        && i + 1 < argList.Count
                        && !argList[i + 1].StartsWith('-'))
                    {
                        i++;

                        workspaceRoot
                            = argList[i];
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

        return new CommandLineOptions(
            checkOnly,
            clearCache,
            daemon,
            daemonServer,
            idleTimeout,
            noCache,
            showHelp,
            showVersion,
            paths,
            useWorkspace,
            workspaceRoot);
    }

    private static bool HasNextValue(
        List<string> argList,
        int currentIndex)
        => currentIndex + 1 < argList.Count
            && !argList[currentIndex + 1]
                .StartsWith(
                    '-');

    private static ArgumentException InvalidDuration(
        string raw)
        => new(
            $"Invalid --idle-timeout value: '{raw}'. Expected a number followed by s, m, or h (e.g. 30s, 5m, 2h).");

    /// <summary>
    /// Parses a duration like <c>30s</c>, <c>5m</c>, or <c>2h</c> into a <see cref="TimeSpan"/>.
    /// Throws <see cref="ArgumentException"/> when the value is missing a unit suffix or
    /// carries an unrecognised one. Kept strict so users get a clear error rather than a
    /// silent fallback to a default unit.
    /// </summary>
    private static TimeSpan ParseDuration(
        string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            throw InvalidDuration(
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
            _ => throw InvalidDuration(raw),
        };
    }
}
