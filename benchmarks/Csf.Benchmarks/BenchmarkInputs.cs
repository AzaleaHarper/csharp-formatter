using System.Reflection;

namespace Csf.Benchmarks;

/// <summary>
/// Representative C# source samples used as benchmark inputs across the pipeline
/// benchmarks. Three sizes — Small (~35 lines), Medium (~210 lines) and Large
/// (~670 lines) — so a regression can be attributed to a particular input scale.
/// <para>
/// The samples are <b>original synthetic code</b> authored for this suite (see
/// <c>Inputs/*.cs.txt</c>, embedded as resources). They are deliberately ordinary
/// production-shaped C# — DTOs, application services, repositories, validators and
/// handlers with realistic method bodies, normal comment density and normal use of
/// LINQ / async / generics — so the measurements reflect the code the formatter
/// meets in the wild, not an artificially dense every-construct stress file.
/// </para>
/// </summary>
internal static class BenchmarkInputs
{
    /// <summary>
    /// Small input (~35 lines): a single typical billing DTO — a guard-clause
    /// constructor, a few properties, a computed property and a <c>ToString</c>.
    /// </summary>
    public static string Small { get; }
        = LoadEmbedded(
            """Csf.Benchmarks.Inputs.Small.cs""");

    /// <summary>
    /// Medium input (~210 lines): a realistic application service — a DI
    /// constructor, ~8 methods, async/await, LINQ, error handling and a couple of
    /// nested helper types. The size of a typical project file.
    /// </summary>
    public static string Medium { get; }
        = LoadEmbedded(
            """Csf.Benchmarks.Inputs.Medium.cs""");

    /// <summary>
    /// Large input (~670 lines): a realistic larger file holding a few related
    /// types — a repository, a validator, a command handler, a pricing calculator
    /// and a caching decorator — at normal real-world density and structure.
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

        return streamReader
            .ReadToEnd();
    }
}
