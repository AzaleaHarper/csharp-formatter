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
    public void Console_WriteLine_With_Args_Keeps_The_Type_Head()
    {
        // `Console.WriteLine(x)` — `Console` is a type, so the link stays on its line and
        // only the argument list chops (spec § 3, § 4).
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
                "Console.WriteLine(\n            x);",
                formatted);
    }

    [Fact]
    public void Console_Out_Is_A_Value_With_A_Model()
    {
        // `Console.Out` resolves to a property, so `.WriteLine` chops from it; `.Out`
        // stays on `Console`, a type (spec § 4).
        const string source
            = """
            using System;

            class C
            {
                void M(string x)
                {
                    Console.Out.WriteLine(x);
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "Console.Out\n            .WriteLine(\n                x);",
                formatted);
    }

    [Fact]
    public void Namespace_Qualified_Type_Is_One_Name()
    {
        // Every receiver up to the type is a namespace or a type, so the dots before the
        // first value receiver (`UTF8`, a property) are never links.
        const string source
            = """
            class C
            {
                void M(string x)
                {
                    System.Text.Encoding.UTF8.GetBytes(x);
                }
            }
            """;

        var formatted
            = FormatWithModel(
                source);

        Assert
            .Contains(
                "System.Text.Encoding.UTF8\n            .GetBytes(\n                x);",
                formatted);
    }

    [Fact]
    public void Heuristic_Fallback_Single_Access_Is_An_Atom()
    {
        // No semantic model, and none needed: a single link with no argument list is an
        // atom whatever its receiver is (spec § 3).
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """order.Name""");

        Assert
            .Equal(
                "order.Name",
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
    public void Heuristic_Fallback_Reads_A_Dotted_Capitalised_Name_As_A_Type()
    {
        // `Console.Out.WriteLine()` with no model: the heuristic reads `Console.Out` as a
        // type name, as it reads `System.Console`, so no link chops; with a model `Out`
        // is a property and `.WriteLine` chops (Console_Out_Is_A_Value_With_A_Model).
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Console.Out.WriteLine()""");

        Assert
            .Equal(
                "Console.Out.WriteLine()",
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .InvocationVisitor
                            .Build(
                                invocationExpressionSyntax)));
    }

    [Theory]
    [InlineData(
        "a lower-case part makes the dotted name a value",
        "Sys.data.Load(x)",
        "Sys.data\n    .Load(\n        x)")]
    [InlineData(
        "every part capitalised reads as a namespace-qualified type",
        "System.Console.WriteLine(x)",
        "System.Console.WriteLine(\n    x)")]
    public void Heuristic_Fallback_Dotted_Name(
        string because,
        string source,
        string expected)
        => Assert
            .True(
                new DocRenderer()
                    .Render(
                        Csf
                            .Layout
                            .Visitors
                            .InvocationVisitor
                            .Build(
                                (InvocationExpressionSyntax)SyntaxFactory
                                    .ParseExpression(
                                        source)))
                    == expected,
                because);

    [Fact]
    public void Heuristic_Fallback_Static_Rooted_Two_Link_Chain_Breaks_From_The_Value()
    {
        // `Guid.NewGuid().ToString()` with no model: `.NewGuid()` stays on its type and
        // `.ToString()` chops from the call, a value (spec § 4).
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """Guid.NewGuid().ToString()""");

        Assert
            .Equal(
                "Guid.NewGuid()\n    .ToString()",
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
    public void Instance_Property_Access_One_Link_Is_An_Atom()
    {
        // `order.Name` — one link, no argument list: an atom beside the `=` line, the
        // receiver's kind notwithstanding (spec § 3).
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

        Assert
            .Contains(
                "var name\n            = order.Name;",
                formatted);
    }

    [Fact]
    public void Qualified_Object_Creation_Is_One_Name()
    {
        // `new Outer.Builder().ToString()` — a qualified type name is a name, so the
        // creation is the receiver whole and only `.ToString()` chops (spec § 4).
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
                "return new Outer.Builder()\n            .ToString();",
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
    public void Static_Rooted_Two_Link_Chain_Breaks_From_The_First_Value_Receiver()
    {
        // `Guid.NewGuid().ToString()` — `.NewGuid()` stays on its type; `.ToString()`
        // chops from the call, the chain's first value receiver (spec § 4).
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

        Assert
            .Contains(
                "= Guid.NewGuid()\n                .ToString();",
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
