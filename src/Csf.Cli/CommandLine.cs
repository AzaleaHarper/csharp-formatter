namespace Csf.Cli;

/// <summary>
/// Plan 1 surface: just the args we need for end-to-end. Plan 6 expands to the full
/// CLI from spec § 9 (--workspace, --workspace-strict, --json, daemon, etc.).
/// </summary>
public sealed record CommandLineOptions(
    bool CheckOnly,
    bool ClearCache,
    bool NoCache,
    bool ShowHelp,
    bool ShowVersion,
    IReadOnlyList<string> Paths,
    bool UseWorkspace)
{
    public const string HelpText
        = """
        csf — opinionated C# formatter

        USAGE:
          csf [OPTIONS] [PATHS...]

        OPTIONS:
          -c, --check       Don't write changes; exit 1 if changes would be made
              --workspace   Enable semantic rewrites via a per-file SemanticModel (default)
              --no-workspace  Disable the semantic layer; semantic rewrites degrade to warnings
              --no-cache    Disable the incremental format cache for this run
              --clear-cache Delete each target repo's .csf-cache and exit
          -V, --version     Print version and exit
          -h, --help        Show this help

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

        var noCache
            = false;

        var showHelp
            = false;

        var showVersion
            = false;

        var useWorkspace
            = true;

        var paths
            = new List<string>();

        foreach (var arg in args)
        {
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
                case "--help":
                case "-h":
                case "-?":
                {
                    showHelp
                        = true;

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
            noCache,
            showHelp,
            showVersion,
            paths,
            useWorkspace);
    }
}
