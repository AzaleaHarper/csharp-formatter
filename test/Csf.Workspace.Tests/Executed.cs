using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Runs C# sources built with some <c>#if</c> symbols, for the tests that prove a reorder keeps
/// what a program computes in every build: the sources are compiled together against the
/// references csf binds with (<see cref="FileSetCompilation"/>), loaded into a collectible
/// <see cref="AssemblyLoadContext"/>, and the <c>public static string Run()</c> of their type
/// <c>Probe</c> is called. Csf.Layout.Tests runs one source with no symbols the same way.
/// </summary>
internal static class Executed
{
    // The probe is compiled in memory from the test's own sources and loaded as it is;
    // neither it nor the test assembly is ever trimmed, so reflecting over it is safe.
    private const string ProbeIsNeverTrimmed
        = "The probe assembly is built in memory and never trimmed.";

    /// <summary>
    /// What <c>Probe.Run()</c> returns with <paramref name="symbols"/> defined. Sources that do
    /// not compile fail the test with their errors.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = ProbeIsNeverTrimmed)]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = ProbeIsNeverTrimmed)]
    internal static string Run(
        IReadOnlyList<string> sources,
        params string[] symbols)
    {
        using MemoryStream image
            = new();

        Emit(
            image,
            sources,
            symbols);

        image
            .Position
            = 0;

        AssemblyLoadContext assemblyLoadContext
            = new(
                "csf-executed-probe",
                isCollectible: true);

        try
        {
            var probe
                = assemblyLoadContext
                    .LoadFromStream(
                        image)
                    .GetTypes()
                    .Single(type => type.Name == "Probe");

            return (string)probe
                .GetMethod(
                    "Run",
                    BindingFlags.Public | BindingFlags.Static,
                    Type.EmptyTypes)!
                .Invoke(
                    null,
                    null)!;
        }
        finally
        {
            assemblyLoadContext
                .Unload();
        }
    }

    private static void Emit(
        MemoryStream image,
        IReadOnlyList<string> sources,
        string[] symbols)
    {
        var parseOptions
            = CSharpParseOptions
                .Default
                .WithPreprocessorSymbols(
                    symbols);

        var emitResult
            = FileSetCompilation
                .Create(
                    [
                        ..sources
                            .Select(
                                source =>
                                    CSharpSyntaxTree
                                        .ParseText(
                                            source,
                                            parseOptions))
                    ])
                .Emit(
                    image);

        Assert
            .True(
                emitResult.Success,
                $"The probe does not compile with [{string.Join(", ", symbols)}]:\n{string
                    .Join(
                        '\n',
                        emitResult
                            .Diagnostics
                            .Where(
                                diagnostic =>
                                    diagnostic
                                        .Severity
                                        == DiagnosticSeverity.Error))}");
    }
}
