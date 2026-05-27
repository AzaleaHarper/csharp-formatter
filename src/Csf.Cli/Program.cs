namespace Csf.Cli;

internal static class Program
{
    private const string Version
        = "0.0.1";

    private static readonly ParameterReorderPrePass.PrePassResult EmptyPrePassResult
        = new(
            InScope: new Dictionary<string, string>(),
            OutOfScope: new Dictionary<string, string>(),
            ReorderDisabledReason: null);

    public static async Task<int> Main(
        string[] args)
    {
        CommandLineOptions commandLineOptions;

        try
        {
            commandLineOptions
                = CommandLineOptions.Parse(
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

        // Namespace the format cache by the identity of every assembly that
        // shapes formatted output, so a change to any of them invalidates it.
        // (FormatCache's own MVID does not move when only Csf.Layout/Workspace
        // change under a deterministic build.)
        Csf
            .Io
            .FormatCache
            .UseBuildIdentity(
                Csf
                    .Io
                    .FormatCache
                    .BuildIdentityOf(
                        typeof(Csf.Domain.Doc)
                            .Assembly,
                        typeof(Csf.Layout.CSharpDocBuilder)
                            .Assembly,
                        typeof(Csf.Render.DocRenderer)
                            .Assembly,
                        typeof(Csf.Workspace.Loading.WorkspaceModel)
                            .Assembly,
                        typeof(FormatRunner)
                            .Assembly));

        // Resolve each file's .editorconfig config once for the whole run. A scope with
        // no .editorconfig yields a resolver that returns CsfOptions.Default for every
        // file, so the rewrite stays byte-identical to csf's unconfigured behavior.
        var csfConfigResolver
            = Csf
                .Workspace
                .CsfConfigResolver
                .ForScope(
                    files
                        .Select(
                            Path.GetFullPath)
                        .ToList());

        // Reorder is a RUN-level decision (spec § 5): a dimension is on only when EVERY
        // in-scope file leaves it enabled — if ANY file disables it, skip it for the whole
        // run (per-file partitioning is out of scope). For is memoized, so resolving each
        // file here also warms the cache the per-file format loop reuses.
        var memberReorderEnabled
            = files
                .All(
                    file =>
                        csfConfigResolver
                            .For(
                                Path.GetFullPath(
                                    file))
                            .ReorderMembers);

        var parameterReorderEnabled
            = files
                .All(
                    file =>
                        csfConfigResolver
                            .For(
                                Path.GetFullPath(
                                    file))
                            .ReorderParameters);

        FormatRunner formatRunner
            = new(
                cache: commandLineOptions
                    .NoCache
                    ? null
                    : new Csf.Io.FormatCache(),
                memberReorderEnabled: memberReorderEnabled,
                resolver: csfConfigResolver);

        var changedCount
            = 0;

        var erroredCount
            = 0;

        // Whole-set pre-pass (workspace mode only): loads the enclosing solution,
        // reorders parameters/members across the whole file set, and returns the
        // rewritten text split into in-scope files (fed to FormatRunner below) and
        // out-of-scope caller files (written/reported here).
        var phaseTimings
            = string.Equals(
                Environment.GetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

        var prePassStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var prePassResult
            = commandLineOptions
                .UseWorkspace
                ? await ParameterReorderPrePass.RunAsync(
                    files,
                    memberReorderEnabled,
                    parameterReorderEnabled)
                : EmptyPrePassResult;

        if (prePassStopwatch is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"[phase] pre-pass: {prePassStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s");
        }

        if (prePassResult
                .ReorderDisabledReason is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: {prePassResult
                        .ReorderDisabledReason}");
        }

        var reorderedSources
            = prePassResult
                .InScope;

        var perFileStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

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

                    var result
                        = await formatRunner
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

        if (perFileStopwatch is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"[phase] per-file format: {perFileStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s over {files
                        .Count} files");
        }

        if (erroredCount > 0)
        {
            return 2;
        }

        var outOfScopeCount
            = await ApplyOutOfScopeRewritesAsync(
                commandLineOptions
                    .CheckOnly,
                prePassResult
                    .OutOfScope);

        if (CheckModeFoundChanges(changedCount + outOfScopeCount, commandLineOptions.CheckOnly))
        {
            return 1;
        }

        return 0;
    }

    private static async Task ApplyOutOfScopeRewriteAsync(
        bool checkOnly,
        string path,
        string text)
    {
        if (checkOnly)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"would rewrite caller: {path}");

            return;
        }

        await Csf
            .Io
            .SourceFileWriter
            .WriteAsync(
                path,
                text);

        Console.WriteLine(
            $"rewrote caller: {path}");
    }

    // Writes (or, under --check, reports) the out-of-scope caller files the reorder
    // had to rewrite. Returns the count, which feeds the --check exit code.
    private static async Task<int> ApplyOutOfScopeRewritesAsync(
        bool checkOnly,
        IReadOnlyDictionary<string, string> outOfScope)
    {
        foreach (var(path, text) in outOfScope)
        {
            await ApplyOutOfScopeRewriteAsync(
                checkOnly,
                path,
                text);
        }

        return outOfScope
            .Count;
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
