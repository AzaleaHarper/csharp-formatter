using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's version guard (<see cref="FormatBuildIdentity"/>) must change on a rebuild
/// of ANY csf assembly: a daemon left alive across a rebuild that changed only Csf.Io (how
/// files are read and written) or Csf.Daemon (the protocol the client speaks to it) served
/// old code to a new client, identity-matched. The guard hashes an explicit list, so this
/// holds that list against the csf assemblies the CLI references, directly or through
/// another: a project added later and left out of the list fails here.
/// </summary>
public sealed class FormatBuildIdentityTests
{
    [Fact]
    public void Every_Csf_Assembly_The_Cli_References_Takes_Part_In_The_Identity()
    {
        var cliAssembly
            = typeof(FormatBuildIdentity)
                .Assembly;

        var expectedNames
            = CsfAssemblyNamesReferencedBy(
                cliAssembly);

        var identityNames
            = FormatBuildIdentity
                .FormattingAssemblies
                .Select(assembly => assembly.GetName().Name!)
                .Order(
                    StringComparer.Ordinal)
                .ToList();

        Assert
            .Equal(
                expectedNames,
                identityNames);

        // Non-vacuous: the two assemblies the guard once left out are in the set.
        Assert
            .Contains(
                "Csf.Io",
                identityNames);

        Assert
            .Contains(
                "Csf.Daemon",
                identityNames);
    }

    // The CLI assembly and every Csf.* assembly reachable from it over assembly references,
    // by name, in ordinal order. The test host is never trimmed, so the reference list it
    // reads is the compiled one.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The test host is never trimmed.")]
    private static List<string> CsfAssemblyNamesReferencedBy(
        Assembly cliAssembly)
    {
        SortedSet<string> names
            = new(
                StringComparer.Ordinal);

        Stack<Assembly> pending
            = new();

        pending
            .Push(
                cliAssembly);

        while (pending.Count > 0)
        {
            var assembly
                = pending
                    .Pop();

            if (!names
                .Add(
                    assembly
                        .GetName()
                        .Name!))
            {
                continue;
            }

            foreach (var reference in assembly
                    .GetReferencedAssemblies()
                    .Where(
                        reference =>
                            reference
                                .Name!
                                .StartsWith(
                                    "Csf.",
                                    StringComparison.Ordinal)))
            {
                pending
                    .Push(
                        Assembly
                            .Load(
                                reference));
            }
        }

        return names
            .ToList();
    }
}
