namespace Csf.Cli;

internal static class Program
{
    private const string Version = "0.0.1";

    private static readonly IReadOnlyDictionary<string, string> EmptyReorderedSources = new Dictionary<string, string>();

    public static async Task<int> Main(
        string[] args)
    {
        CommandLineOptions commandLineOptions;

        try
        {
            commandLineOptions = CommandLineOptions.Parse(
                args);
        }
        catch (ArgumentException ex)
        {
            await Console
                .Error
                .WriteLineAsync(
                    ex
                    .Message);

            return 3;
        }

        if (commandLineOptions.ShowHelp)
        {
            Console.WriteLine(
                CommandLineOptions.HelpText);

            return 0;
        }

        if (commandLineOptions.ShowVersion)
        {
            Console.WriteLine(
                Version);

            return 0;
        }

        if (commandLineOptions.ClearCache)
        {
            foreach (var path in commandLineOptions.Paths)
            {
                Csf
                    .Io
                    .FormatCache
                    .Clear(
                        path);
            }

            return 0;
        }

        List<string> files;

        try
        {
            files
                = FileDiscovery
                    .Discover(
                        commandLineOptions
                        .Paths)
                    .ToList();
        }
        catch (Exception ex)
        {
            await Console
                .Error
                .WriteLineAsync(
                    ex
                    .Message);

            return 3;
        }

        if (files.Count == 0)
        {
            await Console
                .Error
                .WriteLineAsync(
                    "no files found");

            return 0;
        }

        var formatRunner = new FormatRunner(
            commandLineOptions
                .NoCache
                ? null
                : new Csf.Io.FormatCache());

        var changedCount = 0;

        var erroredCount = 0;

        // Whole-set parameter-reorder pre-pass (workspace mode only): runs ONCE over
        // every target file before the per-file pipeline so a reordered method's call
        // sites in other files are rewritten in the same run. Its rewritten text is
        // handed to FormatRunner per file; --check never writes it to disk.
        IReadOnlyDictionary<string, string> reorderedSources
            = commandLineOptions
                .UseWorkspace
                ? await ParameterReorderPrePass.RunAsync(
                    files)
                : EmptyReorderedSources;

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount
            },
            async (file, ct) =>
                {
                    reorderedSources
                        .TryGetValue(
                            file,
                            out string? reorderedSource);

                    var result = await formatRunner
                        .FormatAsync(
                            cancellationToken: ct,
                            checkOnly: commandLineOptions
                            .CheckOnly,
                            path: file,
                            presuppliedSource: reorderedSource,
                            useWorkspace: commandLineOptions
                            .UseWorkspace);

                    // Each switch arm is 2 statements (Interlocked.Increment + console write).
                    // Extracting the Increment into the helper is blocked by ref-across-await
                    // restrictions, and a lambda-based workaround hurts readability without gain.
                    switch (result.Status)
                    {
                        case FormatStatus.Changed:
                        {
                            Interlocked.Increment(
                                ref changedCount);

                            await ReportChangedAsync(
                                result,
                                commandLineOptions
                                    .CheckOnly);

                            break;
                        }
                        case FormatStatus.Errored:
                        {
                            Interlocked.Increment(
                                ref erroredCount);

                            await ReportErroredAsync(
                                result);

                            break;
                        }
                        case FormatStatus.NoChange:
                        {
                            // Silent in non-verbose mode.
                            break;
                        }
                    }

                    // Advisory naming warnings (spec § 4.12) surface for every
                    // non-errored file, regardless of whether it was reformatted.
                    await ReportWarningsAsync(
                        result);
                });

        if (erroredCount > 0)
        {
            return 2;
        }

        if (CheckModeFoundChanges(changedCount, commandLineOptions.CheckOnly))
        {
            return 1;
        }

        return 0;
    }

    // 1c: extracted exit-code condition per rule 2.
    private static bool CheckModeFoundChanges(
        int changedCount,
        bool checkOnly)
        => checkOnly
            && changedCount > 0;

    // 1a: extracted from inline ternary per rule 2.
    private static string FormatActionVerb(
        bool checkOnly)
        => checkOnly
            ? "would format"
            : "formatted";

    // 1b: extracted console-write bodies per rule 3.
    private static Task ReportChangedAsync(
        FormatResult result,
        bool checkOnly)
    {
        Console.WriteLine(
            $"{FormatActionVerb(
                checkOnly)}: {result
                .Path}");

        return Task.CompletedTask;
    }

    private static Task ReportErroredAsync(
        FormatResult result)
        => Console
            .Error
            .WriteLineAsync(
                $"error: {result
                .Path}: {result
                .ErrorMessage}");

    // 1d: non-fatal naming advisories (spec § 4.12) go to stderr, like errors,
    // so they never pollute the formatter's stdout output.
    private static async Task ReportWarningsAsync(
        FormatResult result)
    {
        foreach (string warning in result.Warnings)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"warning: {result
                    .Path}: {warning}");
        }
    }
}
