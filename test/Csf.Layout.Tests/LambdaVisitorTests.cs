using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="LambdaVisitor"/> (spec § 10): <c>=&gt;</c> and the start of the body
/// stay on the parameter line and the body lays out as a <c>return</c> value does; a block
/// body opens <c>{</c> at the indent of the line the lambda starts on; a parenthesized list
/// of one or more parameters chops as a method's does, whatever the width.
/// </summary>
public class LambdaVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Block_Bodied_Lambda_Opens_Its_Brace_At_The_Lambdas_Indent()
    {
        Assert.Equal(
            "async (string trackingNumber,\n       string carrierCode,\n       CancellationToken cancellationToken) =>\n{\n    await Track(\n        trackingNumber);\n}",
            Render(
                """async (string trackingNumber, string carrierCode, CancellationToken cancellationToken) => { await Track(trackingNumber); }"""));
    }

    [Fact]
    public void A_Block_Bodied_Lambdas_List_Holding_A_Block_Comment_Chops_And_Keeps_The_Comment()
        => Assert.Equal(
            "(\n    /* first */ int a,\n    int b) =>\n{\n    return a + b;\n}",
            Render(
                "(/* first */ int a, int b) => { return a + b; }"));

    [Fact]
    public void A_Block_Bodied_Lambdas_List_Holding_A_Line_Comment_Chops_And_Keeps_The_Comment()
        => Assert.Equal(
            "(string trackingNumber, // the tracking number\n string carrierCodeWithALongName,\n CancellationToken cancellationToken) =>\n{\n    return 1;\n}",
            Render(
                "(string trackingNumber, // the tracking number\n string carrierCodeWithALongName, CancellationToken cancellationToken) => { return 1; }"));

    [Fact]
    public void A_Call_Body_Chops_Its_Arguments_From_The_Arrow_Line()
    {
        Assert.Equal(
            "value => Compute(\n    value,\n    \"a literal that fits\")",
            Render(
                "value => Compute(value, \"a literal that fits\")"));
    }

    [Fact]
    public void A_Collection_Body_Opens_Its_Bracket_One_Level_In_From_The_Lambda()
    {
        // The arrow ends the lambda's line and `[` opens below it one level in, as a
        // `return` value's does (spec § 3).
        Assert.Equal(
            "() =>\n    [\n        1,\n        2\n    ]",
            Render(
                "() => [1, 2]"));
    }

    // A comment between the list and `=>` is not placed by the chopped list, so the header
    // keeps its text, however long.
    [Fact]
    public void A_Comment_Between_A_Long_List_And_The_Arrow_Keeps_The_Header_As_Written()
        => Assert.Equal(
            "(string trackingNumber, string carrierCodeWithALongName, CancellationToken token) /* why */ =>\n{\n    return 1;\n}",
            Render(
                "(string trackingNumber, string carrierCodeWithALongName, CancellationToken token) /* why */ => { return 1; }"));

    [Fact]
    public void A_Comment_Between_The_Header_And_The_Body_Keeps_The_One_Line_Text()
    {
        // Neither the header's list nor the body lays this comment out, so the lambda is the
        // plain text however long: no group to break.
        var lambda
            = (LambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """value => /* note */ Compute(value, "a literal that is long enough to run this lambda well past eighty")""");

        Assert.IsType<Csf.Domain.DocText>(
            LambdaVisitor.Build(
                lambda));
    }

    // An empty list has nothing to lay out: a comment in it keeps the lambda's inline text,
    // as one outside the list does.
    [Fact]
    public void A_Comment_In_An_Empty_List_Keeps_The_Inline_Text()
        => Assert.IsType<Csf.Domain.DocText>(
            LambdaVisitor.Build(
                (LambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                    "(/* none */) => 1")));

    [Fact]
    public void A_Comment_Inside_The_Body_Is_Placed_By_The_Bodys_Own_Layout()
        => Assert.Equal(
            "value => Compute(\n    value,\n    /* note */ \"a literal that is long enough to run this lambda well past eighty\")",
            Render(
                """value => Compute(value, /* note */ "a literal that is long enough to run this lambda well past eighty")"""));

    // A comment or directive outside the parameter list is not placed by the wrapped form, so
    // such a lambda keeps its inline text however long: no group to break.
    [Theory]
    [InlineData("(int a, /* b */ int b) => /* sum */ a + b")]
    [InlineData("(int a, int b) /* why */ => a + b")]
    [InlineData("async /* why */ (int a, int b) => a + b")]
    [InlineData("async\n/* why */ (int a, int b) => a + b")]
    public void A_Comment_Outside_The_List_Keeps_The_Inline_Text(
        string lambda)
        => Assert.IsType<Csf.Domain.DocText>(
            LambdaVisitor.Build(
                (LambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                    lambda)));

    // Laying a lambda's body out twice per level costs 2^d body layouts for a nest d deep
    // (depth 12: 22 s); every body must be built once.
    [Fact]
    public void A_Deep_Nest_Of_Lambdas_Renders_Each_Body_Once()
    {
        using var scope
            = SemanticContext.Enter(
                model: null);

        var rendered
            = _renderer
                .Render(
                    ExpressionVisitor.Build(
                        SyntaxFactory.ParseExpression(
                            Nested(
                                24))));

        Assert.Equal(
            24,
            rendered
                .Split(
                    " => ")
                .Length
                - 1);
    }

    // In a flat interpolation hole the header never chops, however long: a break there would
    // split the string the hole sits in.
    [Fact]
    public void A_Lambda_In_A_Flat_Interpolation_Hole_Keeps_Its_Header_On_One_Line()
    {
        using var hole = SemanticContext.EnterFlatInterpolationHole();

        Assert.Equal(
            "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) =>",
            Render(
                "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) => { return 1; }")
                .Split(
                    '\n')[0]);
    }

    [Fact]
    public void A_Lambdas_Attributes_Stay_On_Its_Line_And_Its_Parameters_Chop()
    {
        // Lined up under the `(` at column 44, the second parameter's line would run to 81
        // columns: the list takes the method form, `(` ending its line (spec § 2).
        Assert.Equal(
            "[Authorize(Roles = \"Administrator\")] async (\n    RateTableUpload upload,\n    IRateTableStore store) => await store\n        .Save(\n            upload)",
            Render(
                """[Authorize(Roles = "Administrator")] async (RateTableUpload upload, IRateTableStore store) => await store.Save(upload)"""));
    }

    [Fact]
    public void A_Long_Call_Body_Chops_The_Same_Way()
    {
        // The shape owes nothing to the width: 92 columns flat, it is the one above.
        Assert.Equal(
            "value => Compute(\n    value,\n    \"a literal that is long enough to run this lambda well past eighty\")",
            Render(
                """value => Compute(value, "a literal that is long enough to run this lambda well past eighty")"""));
    }

    [Fact]
    public void A_Long_Parameter_List_Chops_The_Same_Way()
    {
        Assert.Equal(
            "async (string trackingNumber,\n       [FromQuery(Name = \"carrier\")] string carrierCode,\n       CancellationToken cancellationToken) => await Track(\n           trackingNumber)",
            Render(
                """async (string trackingNumber, [FromQuery(Name = "carrier")] string carrierCode, CancellationToken cancellationToken) => await Track(trackingNumber)"""));
    }

    [Fact]
    public void A_Nest_Of_Lambdas_Chops_At_Every_Level_Above_An_Atom_Body()
    {
        // Each `Run(...)` whose lambda's body is a call chops; the innermost, `v4 => 1`,
        // has an atom body and stays beside its `(` (spec § 3, exception 9).
        using var scope
            = SemanticContext.Enter(
                model: null);

        Assert.Equal(
            "Run(\n    v1 => Run(\n        v2 => Run(\n            v3 => Run(v4 => 1))))",
            _renderer
                .Render(
                    ExpressionVisitor.Build(
                        SyntaxFactory.ParseExpression(
                            Nested(
                                4)))));
    }

    // Run(v1 => Run(v2 => ... Run(vN => 1)))
    private static string Nested(
        int depth)
    {
        var expression
            = "1";

        for (
            var level = depth;
            level >= 1;
            level--)
        {
            expression
                = $"Run(v{level} => {expression})";
        }

        return expression;
    }

    [Fact]
    public void A_One_Link_Access_Body_Is_An_Atom()
    {
        // `x => x.IsActive` — the body lays out as the same expression does anywhere, and
        // a single link with no argument list is an atom (spec § 3).
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => x.IsActive""");

        Assert.Equal(
            "x => x.IsActive",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void A_One_Link_Call_Body_With_An_Argument_Chops_As_A_Value_Chain_Does()
    {
        // `x => x.Add(1)` — a one-link call with an argument chops as a chain does (spec
        // § 4); `x => x.ToList()` is an atom and stays (spec § 3).
        Assert.Equal(
            "x => x\n    .Add(\n        1)",
            Render(
                "x => x.Add(1)"));

        Assert.Equal(
            "x => x.ToList()",
            Render(
                "x => x.ToList()"));
    }

    [Fact]
    public void A_Parameter_List_Chops_However_Short()
    {
        // The body continues one level in from the lambda's own line, the parameters' level.
        Assert.Equal(
            "(int first,\n int second) => Compute(\n     first,\n     second,\n     \"a literal long enough to run past eighty\")",
            Render(
                """(int first, int second) => Compute(first, second, "a literal long enough to run past eighty")"""));
    }

    [Fact]
    public void A_Short_List_Holding_A_Line_Comment_Chops_Too()
        => Assert.Equal(
            "(int a, // first\n int b) =>\n{\n    return a + b;\n}",
            Render(
                "(int a, // first\n int b) => { return a + b; }"));

    [Theory]
    [InlineData("(int x) => x")]
    [InlineData("(ref int x) => x")]
    [InlineData("(int x = 1) => x")]
    [InlineData("([A] int x) => x")]
    [InlineData("async (Task x) => await x")]
    public void A_Single_Typed_Parameter_Is_One_Part_And_Stays_On_The_Line(
        string lambda)
        => Assert.Equal(
            lambda,
            Render(
                lambda));

    // In a flat interpolation hole an inline lambda keeps its one-line text, however long: a
    // break there would split the string the hole sits in.
    [Fact]
    public void An_Inline_Lambda_In_A_Flat_Interpolation_Hole_Keeps_Its_Text()
    {
        using var hole = SemanticContext.EnterFlatInterpolationHole();

        Assert.IsType<Csf.Domain.DocText>(
            LambdaVisitor.Build(
                (LambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                    "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) => trackingNumber")));
    }

    [Fact]
    public void An_Inline_Lambdas_List_Holding_A_Line_Comment_Chops_And_Keeps_The_Body_On_The_Arrow_Line()
        => Assert.Equal(
            "(int a, // the first\n int b) => a + b",
            Render(
                "(int a, // the first\n int b) => a + b"));

    [Fact]
    public void An_Inline_Lambdas_Long_List_Holding_A_Block_Comment_Chops_And_Keeps_The_Comment()
        => Assert.Equal(
            "(string trackingNumber,\n /* carrier */ string carrierCodeWithALongName,\n CancellationToken token) => 1",
            Render(
                "(string trackingNumber, /* carrier */ string carrierCodeWithALongName, CancellationToken token) => 1"));

    [Fact]
    public void An_Inline_Lambdas_Short_List_Holding_A_Block_Comment_Chops_And_Keeps_The_Comment()
        => Assert.Equal(
            "(\n    /* first */ int a,\n    int b) => a + b",
            Render(
                "(/* first */ int a, int b) => a + b"));

    [Fact]
    public void Async_Lambda_Preserves_Modifier_And_Stays_Inline()
    {
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """async x => x""");

        Assert.Equal(
            "async x => x",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Block_Bodied_Lambda_Renders_Allman_Body()
    {
        // The brace pair sits at the `x =>` line's indent, the body one level in; a blank
        // line separates the two statements (spec § 8).
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => { Log(x); Process(x); }""");

        Assert.Equal(
            "x =>\n{\n    Log(\n        x);\n\n    Process(\n        x);\n}",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Chain_Body_Breaks_From_The_Arrow_Line()
    {
        // `x => x.First().Last()` — the body is a two-link chain; it starts after the arrow
        // and its links go one level in from the lambda's line.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => x.First().Last()""");

        Assert.Equal(
            "x => x\n    .First()\n    .Last()",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Empty_Block_Lambda_Renders_Empty_Allman_Body()
    {
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => { }""");

        Assert.Equal(
            "x =>\n{\n}",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Implicit_Parameters_Chop_And_A_Pair_Body_Stays_Whole()
    {
        var parenthesizedLambdaExpressionSyntax
            = (ParenthesizedLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """(x, y) => x + y""");

        Assert.Equal(
            "(x,\n y) => x + y",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        parenthesizedLambdaExpressionSyntax)));
    }

    [Fact]
    public void Implicitly_Typed_Parameters_Chop_As_Typed_Ones_Do()
    {
        Assert.Equal(
            "(firstOperandWithALongName,\n secondOperandWithALongName,\n thirdOperandWithALongName) => firstOperandWithALongName",
            Render(
                """(firstOperandWithALongName, secondOperandWithALongName, thirdOperandWithALongName) => firstOperandWithALongName"""));
    }

    [Fact]
    public void Static_Access_Body_Stays_Inline()
    {
        // `x => Status.Active` — the body is a static member access (receiver `Status`
        // is a type), so no link chops and the whole lambda renders on one line.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => Status.Active""");

        Assert.Equal(
            "x => Status.Active",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }

    // The header ends at the lambda's own arrow, not at an `=>` before it in a default value
    // or an attribute's string; a cut there breaks the lambda and the round-trip check refuses
    // the file.
    [Theory]
    [InlineData(
        "(string separator = \" => \", int count) => separator",
        "(string separator = \" => \",\n int count) => separator")]
    [InlineData(
        "[Description(\"a => b\")] (int x, int y) => x",
        "[Description(\"a => b\")] (int x,\n                         int y) => x")]
    public void The_Header_Ends_At_The_Lambdas_Own_Arrow(
        string lambda,
        string expected)
        => Assert.Equal(
            expected,
            Render(
                lambda));

    private string Render(
        string lambda)
        => _renderer
            .Render(
                LambdaVisitor.Build(
                    (LambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                        lambda)));

    [Fact]
    public void Two_Operator_Binary_Body_Chops_Per_Operand()
    {
        // `x => x.Count > 0 && x.IsActive && x.Name != null` — the chain starts after the
        // arrow and breaks one operand per line with the operator first, one level in from
        // the lambda's line. The single-operator `>`/`!=` operands stay whole; the one-link
        // accessor operand is an atom.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory.ParseExpression(
                """x => x.Count > 0 && x.IsActive && x.Name != null""");

        Assert.Equal(
            "x => x.Count > 0\n"
                + "    && x.IsActive\n"
                + "    && x.Name != null",
            _renderer
                .Render(
                    LambdaVisitor.Build(
                        simpleLambdaExpressionSyntax)));
    }
}
