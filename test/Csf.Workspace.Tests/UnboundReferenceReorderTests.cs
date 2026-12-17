using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A reference that binds to nothing (a call into a package that is not restored, a type
/// that does not resolve) blocks by name every family it could reach (#307). Before
/// 2026-12-14 that block reached only families another project owns: a declaration in the
/// same project as the unbound call was reordered, and the call, still passing the old order,
/// bound to the reordered parameters once it compiled.
/// </summary>
public sealed class UnboundReferenceReorderTests
{
    private const string Gate
        = """
        public class Gate
        {
            public string InvokeAsync(object context, string configuration) => "";
        }
        """;

    [Fact]
    public void A_Call_That_Binds_Is_Rewritten_With_The_Reorder()
    {
        var output
            = Reordered(
                """
                class Startup
                {
                    string Build() => new Gate().InvokeAsync(1, "x");
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(string configuration, object context)",
                output[0]);

        Assert
            .Contains(
                "InvokeAsync(\"x\", 1)",
                output[1]);
    }

    [Fact]
    public void A_Call_That_Binds_To_Nothing_In_The_Same_Project_Keeps_The_Order()
    {
        var output
            = Reordered(
                """
                class Startup
                {
                    void Build() => missing.InvokeAsync(1, "x");
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Typeof_That_Binds_To_Nothing_In_The_Same_Project_Keeps_The_Order()
    {
        var output
            = Reordered(
                """
                using G = Missing.Gate;

                class Startup
                {
                    System.Type Build() => typeof(G);
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    private static string[] Reordered(
        string second)
        => WholeSetParameterReorder
            .Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "first.cs",
                        Gate),
                    new WholeSetParameterReorder.FileText(
                        "second.cs",
                        second),
                ])
            .Select(
                file => file
                    .Source)
            .ToArray();
}
