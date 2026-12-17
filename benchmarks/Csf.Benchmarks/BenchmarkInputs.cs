using System.Reflection;

namespace Csf.Benchmarks;

/// <summary>
/// Benchmark inputs at three sizes, so a regression can be attributed to an input scale.
/// <para>
/// The samples are original synthetic code (<c>Inputs/*Input.txt</c>, embedded as
/// resources), deliberately ordinary production-shaped C# — DTOs, services, repositories,
/// validators and handlers at normal comment density with normal LINQ / async / generics —
/// so the measurements reflect the code the formatter meets, not a dense every-construct
/// stress file.
/// </para>
/// </summary>
internal static class BenchmarkInputs
{
    /// <summary>
    /// ~35 lines: a billing DTO — a guard-clause constructor, a few properties, a computed
    /// property and a <c>ToString</c>.
    /// </summary>
    public static string Small { get; }
        = LoadEmbedded(
            """Csf.Benchmarks.Inputs.Small.cs""");

    /// <summary>
    /// ~210 lines: an application service — a DI constructor, ~8 methods, async/await,
    /// LINQ, error handling and a couple of nested helper types; the size of a typical file.
    /// </summary>
    public static string Medium { get; }
        = LoadEmbedded(
            """Csf.Benchmarks.Inputs.Medium.cs""");

    /// <summary>
    /// ~670 lines: a few related types — a repository, a validator, a command handler, a
    /// pricing calculator and a caching decorator.
    /// </summary>
    public static string Large { get; }
        = LoadEmbedded(
            """Csf.Benchmarks.Inputs.Large.cs""");

    private static string LoadEmbedded(
        string resourceName)
    {
        var assembly
            = Assembly.GetExecutingAssembly();

        using var stream
            = assembly
                .GetManifestResourceStream(
                    resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded benchmark input '{resourceName}' not found.");

        using StreamReader streamReader
            = new(
                stream);

        return streamReader.ReadToEnd();
    }
}
