namespace Csf.Cli;

internal static class Program
{
    private const string Version = "0.0.1";

    public static async Task<int> Main(string[] args)
    {
        CommandLineOptions options;
        try
        {
            options = CommandLineOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 3;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(CommandLineOptions.HelpText);
            return 0;
        }

        if (options.ShowVersion)
        {
            Console.WriteLine(Version);
            return 0;
        }

        List<string> files;
        try
        {
            files = FileDiscovery.Discover(options.Paths).ToList();
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 3;
        }

        if (files.Count == 0)
        {
            await Console.Error.WriteLineAsync("no files found");
            return 0;
        }

        var runner = new FormatRunner();
        var changedCount = 0;
        var erroredCount = 0;

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            async (file, ct) =>
            {
                var result = await runner.FormatAsync(file, options.CheckOnly, ct);
                switch (result.Status)
                {
                    case FormatStatus.Changed:
                        Interlocked.Increment(ref changedCount);
                        Console.WriteLine($"{(options.CheckOnly ? "would format" : "formatted")}: {result.Path}");
                        break;
                    case FormatStatus.Errored:
                        Interlocked.Increment(ref erroredCount);
                        await Console.Error.WriteLineAsync($"error: {result.Path}: {result.ErrorMessage}");
                        break;
                    case FormatStatus.NoChange:
                        // Silent in non-verbose mode.
                        break;
                }
            });

        if (erroredCount > 0)
        {
            return 2;
        }

        if (options.CheckOnly && changedCount > 0)
        {
            return 1;
        }

        return 0;
    }
}
