using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="MemberAccessVisitor"/>. Plan 2 / Task 15 introduced the
/// inline form; the member-access chain-chop (a chain of 2+ <c>.</c> operators
/// chops one accessor per line, identical in shape to the invocation chain-chop)
/// was added later — see the visitor's remarks.
/// </summary>
public class MemberAccessVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    // C# "Color Color": a property or field named as its type, read in static code. Without its
    // project loaded the type does not resolve, and `CrewPositions.Pilot` (the enum's member)
    // must not read as the instance variable's, which static code cannot reach, and break
    // `CrewPositions` above `.Pilot` (2026-12-13; every case: ReceiverClassifierTests).
    [Theory]
    [InlineData(
        "a property, its type unresolved",
        "public class R { public CrewPositions CrewPositions { get; } public static CrewPositions All() { RET } }")]
    [InlineData(
        "a property, its type resolved",
        "public enum CrewPositions { Pilot = 1, Steward = 2, Quartermaster = 4, } public class R { public CrewPositions CrewPositions { get; } public static CrewPositions All() { RET } }")]
    [InlineData(
        "a field, its type unresolved",
        "public class R { public CrewPositions CrewPositions; public static CrewPositions All() { RET } }")]
    public void A_Name_Its_Type_Shares_Keeps_The_Types_Member_With_It(
        string because,
        string source)
        => Assert.True(
            RenderWithModel(
                source
                    .Replace(
                        "RET",
                        "return CrewPositions.Pilot | CrewPositions.Steward | CrewPositions.Quartermaster;"))
                .Contains(
                    "        return CrewPositions.Pilot\n            | CrewPositions.Steward\n            | CrewPositions.Quartermaster;\n"),
            because);

    // A chain of two, since a single link is an atom whatever its receiver: the first
    // link's break shows the name read as a value.
    [Theory]
    [InlineData(
        "a resolved type: the model says the property's member, which chops",
        "public class Holder { public int Count; } public class R { public Holder Holder { get; } public string Get() { return Holder.Count.ToString(); } }",
        "        return Holder\n            .Count\n            .ToString();\n")]
    [InlineData(
        "an unresolved type of another name: the name is a value, which chops",
        "public class R { public Holder Current { get; } public string Get() { return Current.Count.ToString(); } }",
        "        return Current\n            .Count\n            .ToString();\n")]
    public void A_Value_Receiver_Still_Chops(
        string because,
        string source,
        string expected)
        => Assert.True(
            RenderWithModel(
                source)
                .Contains(
                    expected),
            because);

    /// <summary>Renders <paramref name="source"/> with a model of it alone, as csf has for a file outside a loaded project.</summary>
    private string RenderWithModel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        using var scope
            = SemanticContext.Enter(
                CSharpCompilation.Create(
                    "probe",
                    [
                        syntaxTree,
                    ])
                    .GetSemanticModel(
                        syntaxTree));

        return _renderer
            .Render(
                CSharpDocBuilder.Build(
                    (CompilationUnitSyntax)syntaxTree
                        .GetRoot()));
    }

    [Fact]
    public void Mixed_Property_And_Call_Chain_Chops()
    {
        // `x.Value.Method()` — one bare property link + one invocation link =
        // two `.` operators. Chops, just like a pure invocation chain.
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                """x.Value.Method()""");

        Assert.Equal(
            "x\n    .Value\n    .Method()",
            _renderer
                .Render(
                    InvocationVisitor.Build(
                        invocationExpressionSyntax)));
    }

    [Fact]
    public void Single_Dot_Instance_Receiver_Is_An_Atom()
    {
        // A single link with no argument list is an atom on any receiver (spec § 3), so
        // the value receiver `s` does not make `.Length` chop.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """s.Length""");

        Assert.Equal(
            "s.Length",
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Single_Dot_Type_Receiver_Stays_Inline()
    {
        // `string.Empty` — `string` is a type (predefined-type receiver), so the
        // `.Empty` link stays inline.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """Guid.Empty""");

        Assert.Equal(
            "Guid.Empty",
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        memberAccessExpressionSyntax)));
    }

    [Fact]
    public void This_Member_Access_Is_An_Atom()
    {
        // `this` is a value, but one link with no arguments is an atom (spec § 3).
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """this.x""");

        Assert.Equal(
            "this.x",
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Three_Dot_Property_Chain_Chops_All_Accessors()
    {
        // The user's real-corpus case: `expected.ww.ww.ww`. Three `.` operators,
        // every accessor on its own continuation line.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """expected.ww.ww.ww""");

        Assert.Equal(
            "expected\n    .ww\n    .ww\n    .ww",
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        memberAccessExpressionSyntax)));
    }

    [Fact]
    public void Two_Dot_Property_Chain_Chops()
    {
        // `obj.Foo.Bar` — two `.` operators, a pure property chain. It chops:
        // receiver on its own line, each `.accessor` on a continuation line.
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                """obj.Foo.Bar""");

        Assert.Equal(
            "obj\n    .Foo\n    .Bar",
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        memberAccessExpressionSyntax)));
    }

    [Theory]
    [InlineData(
        "Make(1).Id",
        "Make(\n    1)\n    .Id")]
    [InlineData(
        "new Order(1).Id",
        "new Order(\n    1)\n    .Id")]
    [InlineData(
        "(a + b + c).Id",
        "(a\n    + b\n    + c)\n    .Id")]
    [InlineData(
        "Make().Id",
        "Make().Id")]
    [InlineData(
        "(a + b).Id",
        "(a + b).Id")]
    [InlineData(
        "\"text\".Length",
        "\"text\".Length")]
    public void A_Single_Member_Link_Leaves_Its_Receiver_Only_When_The_Receiver_Breaks(
        string expression,
        string expected)
    {
        // A one-line receiver gives the link no line of its own to start (spec § 3, § 4).
        Assert.Equal(
            expected,
            _renderer
                .Render(
                    MemberAccessVisitor.Build(
                        (MemberAccessExpressionSyntax)SyntaxFactory.ParseExpression(
                            expression))));
    }
}
