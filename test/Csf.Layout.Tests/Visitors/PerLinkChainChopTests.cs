using Csf.Render;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// The per-link chain-chop rule (spec § 4, refined). Each <c>.Member</c> link is
/// decided independently by its receiver: a link whose receiver is a value / instance
/// chops onto its own continuation line; a link whose receiver is a type reference
/// (a static member access) stays inline, attached to the type name.
/// <para>
/// These cases run end-to-end through <see cref="CSharpDocBuilder"/> with a real
/// <see cref="SemanticModel"/> so receiver classification uses the semantic model, not
/// the casing fallback.
/// </para>
/// </summary>
public sealed class PerLinkChainChopTests
{
    [Fact]
    public void All_Instance_Chain_Chops_Every_Link()
    {
        // `a.B.C` — every receiver is a value, so both `.B` and `.C` chop.
        const string source
            = """
            class C
            {
                int M(A a)
                {
                    return a.B.C;
                }
            }

            class A
            {
                public B B { get; set; }
            }

            class B
            {
                public int C { get; set; }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "return a\n",
                formatted);

        Assert
            .Contains(
                "            .B\n",
                formatted);

        Assert
            .Contains(
                "            .C;",
                formatted);
    }

    [Fact]
    public void Console_WriteLine_With_Args_Splits_After_The_Type()
    {
        // `Console.WriteLine(x)` — `Console` is a type, the link stays inline; the
        // argument list still chops per spec § 3.
        const string source
            = """
            using System;

            class C
            {
                void M(string x)
                {
                    Console.WriteLine(x);
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "Console\n            .WriteLine(\n",
                formatted);

        Assert
            .Contains(
                "        x);",
                formatted);
    }

    [Fact]
    public void Heuristic_Fallback_Lowercase_Receiver_Chops()
    {
        // No semantic model: the casing heuristic treats lower-case identifier
        // `order` as a value, so `.Name` chops.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """order.Name""");

        Assert
            .Equal(
                "order\n    .Name",
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .MemberAccessVisitor
                            .Build(
                                memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Heuristic_Fallback_Static_Rooted_Three_Link_Chain_Chops_Every_Link()
    {
        // `Console.Out.WriteLine()` with no model: 2 links beyond the `Console`
        // receiver — both chop, so all three names land on their own lines.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Console.Out.WriteLine()""");

        Assert
            .Equal(
                "Console\n    .Out\n    .WriteLine()",
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .InvocationVisitor
                            .Build(
                                invocationExpressionSyntax)));
    }

    [Fact]
    public void Heuristic_Fallback_Static_Rooted_Two_Link_Chain_Chops_Every_Link()
    {
        // `Guid.NewGuid().ToString()` with no model: 2 links, so the chain-length
        // gate chops every link — even the leading static `.NewGuid` link — without
        // consulting the per-link static/instance test.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Guid.NewGuid().ToString()""");

        Assert
            .Equal(
                "Guid\n    .NewGuid()\n    .ToString()",
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .InvocationVisitor
                            .Build(
                                invocationExpressionSyntax)));
    }

    [Fact]
    public void Heuristic_Fallback_Uppercase_Receiver_Stays_Inline()
    {
        // No semantic model: the casing heuristic treats upper-case identifier
        // `Guid` as a type, so `.NewGuid()` stays inline.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Guid.NewGuid()""");

        Assert
            .Equal(
                "Guid.NewGuid()",
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .InvocationVisitor
                            .Build(
                                invocationExpressionSyntax)));
    }

    [Fact]
    public void Instance_Method_Call_One_Link_Chops()
    {
        // `orderService.Process(order)` — receiver `orderService` is a local (a value),
        // so the single `.Process` link chops onto its own +4 continuation line.
        const string source
            = """
            class C
            {
                void M(OrderService orderService, Order order)
                {
                    var result = orderService.Process(order);
                }
            }

            class OrderService
            {
                public int Process(Order order) => 0;
            }

            class Order
            {
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        // The instance receiver makes the `.Process` link chop; the wrapping RHS in
        // turn moves below the `=`. The chain dot sits a flat +4 past the receiver.
        Assert
            .Contains(
                "orderService\n",
                formatted);

        Assert
            .Contains(
                ".Process(",
                formatted);

        Assert
            .DoesNotContain(
                "orderService.Process",
                formatted);
    }

    [Fact]
    public void Instance_Property_Access_One_Link_Chops()
    {
        // `order.Name` — receiver `order` is a parameter (a value), so the single
        // `.Name` link chops.
        const string source
            = """
            class C
            {
                string M(Order order)
                {
                    var name = order.Name;
                    return name;
                }
            }

            class Order
            {
                public string Name { get; set; }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        // The instance receiver makes the `.Name` link chop.
        Assert
            .Contains(
                "order\n",
                formatted);

        Assert
            .Contains(
                ".Name;",
                formatted);

        Assert
            .DoesNotContain(
                "order.Name",
                formatted);
    }

    [Fact]
    public void Qualified_Object_Creation_In_Wrapping_Chain_Splits_Type_Name()
    {
        // `new Outer.Builder().ToString()` — when the chain wraps, the qualified
        // type name `Outer.Builder` splits: `new Outer` is the receiver and the
        // `.Builder()` segment chops onto its own line alongside `.ToString()`,
        // so every dot in the wrapped chain is outdented uniformly.
        const string source
            = """
            class C
            {
                string M()
                {
                    return new Outer.Builder().ToString();
                }
            }

            class Outer
            {
                public class Builder
                {
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "return new Outer\n",
                formatted);

        Assert
            .Contains(
                "            .Builder()\n",
                formatted);

        Assert
            .Contains(
                "            .ToString();",
                formatted);
    }

    [Fact]
    public void Qualified_Type_Name_In_Type_Position_Does_Not_Chop()
    {
        // A dotted type name in type position is a QualifiedNameSyntax, not a
        // member-access expression — it must never chop.
        const string source
            = """
            class C
            {
                System.Collections.Generic.List<int> M(System.Collections.Generic.List<int> items)
                {
                    return items;
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "System.Collections.Generic.List<int> M(",
                formatted);

        Assert
            .DoesNotContain(
                ".Collections\n",
                formatted);

        Assert
            .DoesNotContain(
                ".Generic\n",
                formatted);
    }

    [Fact]
    public void Static_Method_Call_One_Link_Stays_Inline()
    {
        // `Guid.NewGuid()` — receiver `Guid` is a type, so the `.NewGuid` link stays
        // inline; the declaration's `=` still breaks onto its own continuation line.
        const string source
            = """
            using System;

            class C
            {
                void M()
                {
                    var id = Guid.NewGuid();
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "var id\n            = Guid.NewGuid();",
                formatted);
    }

    [Fact]
    public void Static_Property_Access_Stays_Inline()
    {
        // `Task.CompletedTask` — receiver `Task` is a type, so the `.CompletedTask`
        // link stays inline.
        const string source
            = """
            using System.Threading.Tasks;

            class C
            {
                Task M()
                {
                    return Task.CompletedTask;
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "return Task.CompletedTask;",
                formatted);
    }

    [Fact]
    public void Static_Rooted_Two_Link_Chain_Chops_Every_Link()
    {
        // `Guid.NewGuid().ToString()` — 2 links, so EVERY link chops, including the
        // leading static `.NewGuid` link. The 1-link static-stays-inline exception
        // no longer applies once the chain reaches 2+ links.
        const string source
            = """
            using System;

            class C
            {
                void M()
                {
                    var s = Guid.NewGuid().ToString();
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        // `Guid` is alone on the receiver line; both `.NewGuid()` and `.ToString()`
        // chop onto their own continuation lines.
        Assert
            .Contains(
                "Guid\n",
                formatted);

        Assert
            .Contains(
                ".NewGuid()\n",
                formatted);

        Assert
            .Contains(
                ".ToString();",
                formatted);

        Assert
            .DoesNotContain(
                "Guid.NewGuid()",
                formatted);
    }

    /// <summary>
    /// Formats <paramref name="source"/> with a semantic model bound to its rewritten
    /// tree — the same path the CLI takes in workspace mode.
    /// </summary>
    private static string FormatWithModel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var root
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        var rewritten
            = CSharpDocBuilder
                .Rewrite(
                    root);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    rewritten
                        .SyntaxTree);

        return new DocRenderer()
            .Render(
                CSharpDocBuilder
                    .Build(
                        rewritten,
                        semanticModel));
    }
}
