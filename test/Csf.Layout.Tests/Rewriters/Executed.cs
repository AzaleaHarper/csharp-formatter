using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Runs a C# snippet, for the tests that prove a rewrite keeps what a program
/// computes: the snippet is compiled against the references the semantic rewriters
/// bind with (<see cref="FileSetCompilation"/>), loaded into a collectible
/// <see cref="AssemblyLoadContext"/>, and the <c>public static string Run()</c> of
/// its type <c>Probe</c> is called. A test runs the source and the rewritten source
/// and asserts the two results are equal.
/// </summary>
internal static class Executed
{
    // The probe is compiled in memory from the test's own source and loaded as it is;
    // neither it nor the test assembly is ever trimmed, so reflecting over it is safe.
    private const string ProbeIsNeverTrimmed
        = "The probe assembly is built in memory and never trimmed.";

    /// <summary>
    /// What <c>Probe.Run()</c> returns, or <c>threw</c> and the name of the exception's
    /// type when it throws, so a rewrite that makes a program throw shows as a different
    /// result. A snippet that does not compile fails the test with its errors.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = ProbeIsNeverTrimmed)]
    internal static string Run(
        string source)
    {
        using MemoryStream image
            = new();

        Emit(
            image,
            source);

        image
            .Position
            = 0;

        AssemblyLoadContext assemblyLoadContext
            = new(
                "csf-executed-probe",
                isCollectible: true);

        try
        {
            return Invoke(
                RunMethod(
                    assemblyLoadContext
                        .LoadFromStream(
                            image)));
        }
        finally
        {
            assemblyLoadContext
                .Unload();
        }
    }

    private static void Emit(
        MemoryStream image,
        string source)
    {
        var emitResult
            = FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source)
                    ])
                .Emit(
                    image);

        if (emitResult
            .Success)
        {
            return;
        }

        var errors
            = emitResult
                .Diagnostics
                .Where(
                    diagnostic => diagnostic
                        .Severity
                        == DiagnosticSeverity.Error);

        Assert
            .Fail(
                $"The probe does not compile:\n{string
                    .Join(
                        '\n',
                        errors)}\n{source}");
    }

    private static string Invoke(
        MethodInfo run)
    {
        try
        {
            return (string?)run
                .Invoke(
                    null,
                    null)
                ?? "null";
        }
        catch (TargetInvocationException exception)
        when (exception
                .InnerException is { } thrown)
        {
            return $"threw {thrown
                .GetType()
                .Name}";
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = ProbeIsNeverTrimmed)]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = ProbeIsNeverTrimmed)]
    private static MethodInfo RunMethod(
        Assembly assembly)
    {
        var probe
            = assembly
                .GetTypes()
                .SingleOrDefault(
                    type => type.Name == "Probe");

        Assert
            .NotNull(
                probe);

        var run
            = probe
                .GetMethod(
                    "Run",
                    BindingFlags.Public | BindingFlags.Static,
                    Type.EmptyTypes);

        Assert
            .NotNull(
                run);

        Assert
            .Equal(
                typeof(string),
                run
                    .ReturnType);

        return run;
    }
}
