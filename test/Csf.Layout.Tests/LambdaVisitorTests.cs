using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="LambdaVisitor"/>. Plan 4 / Task 24b rule 3 — a lambda whose
/// body contains no member-access / invocation chain renders FULLY inline, even when
/// the body holds a binary operator (rule 1's wrapping is suppressed inside an inline
/// lambda body). A chain body, a switch-expression body, or a block body makes the
/// lambda wrap (<c>=&gt;</c> at line end, body on the next line / Allman brace pair).
/// </summary>
public class LambdaVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Block_Bodied_Lambda_Opens_Its_Brace_At_The_Parameters_Indent()
    {
        Assert
            .Equal(
                "async (\n    string trackingNumber,\n    string carrierCode,\n    CancellationToken cancellationToken) =>\n    {\n        await Track(\n            trackingNumber);\n    }",
                Render(
                    """async (string trackingNumber, string carrierCode, CancellationToken cancellationToken) => { await Track(trackingNumber); }"""));
    }

    [Fact]
    public void A_Block_Bodied_Lambdas_List_Holding_A_Line_Comment_Chops_And_Keeps_The_Comment()
        => Assert
            .Equal(
                "(\n    string trackingNumber, // the tracking number\n    string carrierCodeWithALongName,\n    CancellationToken cancellationToken) =>\n    {\n        return 1;\n    }",
                Render(
                    "(string trackingNumber, // the tracking number\n string carrierCodeWithALongName, CancellationToken cancellationToken) => { return 1; }"));

    [Fact]
    public void A_Call_Body_Chops_Its_Arguments_From_The_Arrow_Line()
    {
        Assert
            .Equal(
                "value => Compute(\n    value,\n    \"a literal that fits\")",
                Render(
                    "value => Compute(value, \"a literal that fits\")"));
    }

    // A comment between the list and `=>` is not placed by the chopped list, so the header
    // keeps its text, however long.
    [Fact]
    public void A_Comment_Between_A_Long_List_And_The_Arrow_Keeps_The_Header_As_Written()
        => Assert
            .Equal(
                "(string trackingNumber, string carrierCodeWithALongName, CancellationToken token) /* why */ =>\n    {\n        return 1;\n    }",
                Render(
                    "(string trackingNumber, string carrierCodeWithALongName, CancellationToken token) /* why */ => { return 1; }"));

    [Fact]
    public void A_Comment_Between_The_Header_And_The_Body_Keeps_The_One_Line_Text()
    {
        // Neither the header's list nor the body lays this comment out, so the lambda is the
        // plain text however long: no group to break.
        var lambda
            = (LambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """value => /* note */ Compute(value, "a literal that is long enough to run this lambda well past eighty")""");

        Assert
            .IsType<Csf.Domain.DocText>(
                LambdaVisitor
                    .Build(
                        lambda));
    }

    // An empty list has nothing to lay out: a comment in it keeps the lambda's inline text,
    // as one outside the list does.
    [Fact]
    public void A_Comment_In_An_Empty_List_Keeps_The_Inline_Text()
        => Assert
            .IsType<Csf.Domain.DocText>(
                LambdaVisitor
                    .Build(
                        (LambdaExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                "(/* none */) => 1")));

    [Fact]
    public void A_Comment_Inside_The_Body_Is_Placed_By_The_Bodys_Own_Layout()
        => Assert
            .Equal(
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
        => Assert
            .IsType<Csf.Domain.DocText>(
                LambdaVisitor
                    .Build(
                        (LambdaExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                lambda)));

    // In a flat interpolation hole the header never chops, however long: a break there would
    // split the string the hole sits in.
    [Fact]
    public void A_Lambda_In_A_Flat_Interpolation_Hole_Keeps_Its_Header_On_One_Line()
    {
        using var hole
            = SemanticContext.EnterFlatInterpolationHole();

        Assert
            .Equal(
                "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) =>",
                Render(
                    "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) => { return 1; }")
                    .Split(
                        '\n')[0]);
    }

    [Fact]
    public void A_Lambdas_Attributes_Stay_On_Its_Line_And_Its_Parameters_Chop()
    {
        Assert
            .Equal(
                "[Authorize(Roles = \"Administrator\")] async (\n    RateTableUpload upload,\n    IRateTableStore store) => await store\n    .Save(\n        upload)",
                Render(
                    """[Authorize(Roles = "Administrator")] async (RateTableUpload upload, IRateTableStore store) => await store.Save(upload)"""));
    }

    [Fact]
    public void A_Long_Call_Body_Chops_The_Same_Way()
    {
        // The shape owes nothing to the width: 92 columns flat, it is the one above.
        Assert
            .Equal(
                "value => Compute(\n    value,\n    \"a literal that is long enough to run this lambda well past eighty\")",
                Render(
                    """value => Compute(value, "a literal that is long enough to run this lambda well past eighty")"""));
    }

    [Fact]
    public void A_Nest_Of_Lambdas_Chops_At_Every_Level()
    {
        using var scope
            = SemanticContext
                .Enter(
                    model: null);

        Assert
            .Equal(
                "Run(\n    v1 => Run(\n        v2 => Run(\n            v3 => Run(\n                v4 => 1))))",
                _renderer
                    .Render(
                        ExpressionVisitor
                            .Build(
                                SyntaxFactory
                                    .ParseExpression(
                                        Nested(
                                            4)))));
    }

    [Fact]
    public void A_One_Link_Access_Body_Chops_As_A_Value_Chain_Does()
    {
        // `x => x.IsActive` — the body lays out as the same expression does anywhere, and a
        // link on a value receiver chops (spec § 4).
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => x.IsActive""");

        Assert
            .Equal(
                "x => x\n    .IsActive",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void A_One_Link_Call_Body_Chops_As_A_Value_Chain_Does()
    {
        // `x => x.ToList()` — a one-link call on a value receiver chops as a chain does.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => x.ToList()""");

        Assert
            .Equal(
                "x => x\n    .ToList()",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void A_Parameter_List_That_Fits_Stays_On_Its_Line()
    {
        Assert
            .Equal(
                "(int first, int second) => Compute(\n    first,\n    second,\n    \"a literal long enough to run past eighty\")",
                Render(
                    """(int first, int second) => Compute(first, second, "a literal long enough to run past eighty")"""));
    }

    [Fact]
    public void A_Parameter_List_Too_Long_For_Its_Line_Puts_Each_Parameter_On_A_Line_Of_Its_Own()
    {
        Assert
            .Equal(
                "async (\n    string trackingNumber,\n    [FromQuery(Name = \"carrier\")] string carrierCode,\n    CancellationToken cancellationToken) => await Track(\n    trackingNumber)",
                Render(
                    """async (string trackingNumber, [FromQuery(Name = "carrier")] string carrierCode, CancellationToken cancellationToken) => await Track(trackingNumber)"""));
    }

    [Fact]
    public void A_Short_List_Holding_A_Block_Comment_Stays_On_Its_Line()
        => Assert
            .Equal(
                "(/* first */ int a, int b) =>\n    {\n        return a + b;\n    }",
                Render(
                    "(/* first */ int a, int b) => { return a + b; }"));

    [Fact]
    public void A_Short_List_Holding_A_Line_Comment_Still_Chops()
        => Assert
            .Equal(
                "(\n    int a, // first\n    int b) =>\n    {\n        return a + b;\n    }",
                Render(
                    "(int a, // first\n int b) => { return a + b; }"));

    // In a flat interpolation hole an inline lambda keeps its one-line text, however long: a
    // break there would split the string the hole sits in.
    [Fact]
    public void An_Inline_Lambda_In_A_Flat_Interpolation_Hole_Keeps_Its_Text()
    {
        using var hole
            = SemanticContext.EnterFlatInterpolationHole();

        Assert
            .IsType<Csf.Domain.DocText>(
                LambdaVisitor
                    .Build(
                        (LambdaExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                "(string trackingNumber, string carrierCodeWithALongName, CancellationToken cancellationToken) => trackingNumber")));
    }

    [Fact]
    public void An_Inline_Lambdas_List_Holding_A_Line_Comment_Chops_And_Keeps_The_Body_On_The_Arrow_Line()
        => Assert
            .Equal(
                "(\n    int a, // the first\n    int b) => a + b",
                Render(
                    "(int a, // the first\n int b) => a + b"));

    [Fact]
    public void An_Inline_Lambdas_Long_List_Holding_A_Block_Comment_Chops_And_Keeps_The_Comment()
        => Assert
            .Equal(
                "(\n    string trackingNumber,\n    /* carrier */ string carrierCodeWithALongName,\n    CancellationToken token) => 1",
                Render(
                    "(string trackingNumber, /* carrier */ string carrierCodeWithALongName, CancellationToken token) => 1"));

    [Fact]
    public void An_Inline_Lambdas_Short_List_Holding_A_Block_Comment_Stays_On_Its_Line()
        => Assert
            .Equal(
                "(/* first */ int a, int b) => a + b",
                Render(
                    "(/* first */ int a, int b) => a + b"));

    [Fact]
    public void Async_Lambda_Preserves_Modifier_And_Stays_Inline()
    {
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """async x => x""");

        Assert
            .Equal(
                "async x => x",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Binary_Body_Stays_Inline_Rule_1_Suppressed()
    {
        // `(x, y) => x + y` — the body has a binary operator but no chain, so rule 1's
        // wrapping is suppressed and the lambda renders inline.
        var parenthesizedLambdaExpressionSyntax
            = (ParenthesizedLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """(x, y) => x + y""");

        Assert
            .Equal(
                "(x, y) => x + y",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                parenthesizedLambdaExpressionSyntax)));
    }

    [Fact]
    public void Block_Bodied_Lambda_Renders_Allman_Body()
    {
        // `x => { Log(x); Process(x); }` — `=>` at end of header, then an Allman
        // brace pair aligned one indent level (+4) under the `x =>` line, with the
        // block body a further +4 inside. Plan 4 Task 24i: the two body statements
        // breathe — a blank line separates them.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => { Log(x); Process(x); }""");

        Assert
            .Equal(
                "x =>\n    {\n        Log(\n            x);\n\n        Process(\n            x);\n    }",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Chain_Body_Breaks_From_The_Arrow_Line()
    {
        // `x => x.First().Last()` — the body is a two-link chain; it starts after the arrow
        // and its links go one level in from the lambda's line.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => x.First().Last()""");

        Assert
            .Equal(
                "x => x\n    .First()\n    .Last()",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    // Each layout that read a lambda's body once laid it out again, so a nest d deep cost 2^d
    // body layouts (depth 12: 22 s). Within a document build each body is laid out once,
    // whatever its depth and however many readers share it.
    [Fact]
    public void Each_Nested_Lambdas_Body_Is_Laid_Out_Once()
    {
        using var scope
            = SemanticContext
                .Enter(
                    model: null);

        ExpressionVisitor
            .Build(
                SyntaxFactory
                    .ParseExpression(
                        Nested(
                            12)));

        Assert
            .Equal(
                12,
                SemanticContext.LambdaBodies!
                    .Builds);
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
    public void Empty_Block_Lambda_Renders_Empty_Allman_Body()
    {
        // The empty brace pair aligns under the `x =>` line — `{` and `}` at +4.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => { }""");

        Assert
            .Equal(
                "x =>\n    {\n    }",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    [Fact]
    public void Implicitly_Typed_Parameters_Chop_As_Typed_Ones_Do()
    {
        Assert
            .Equal(
                "(\n    firstOperandWithALongName,\n    secondOperandWithALongName,\n    thirdOperandWithALongName) => firstOperandWithALongName",
                Render(
                    """(firstOperandWithALongName, secondOperandWithALongName, thirdOperandWithALongName) => firstOperandWithALongName"""));
    }

    [Fact]
    public void Static_Access_Body_Stays_Inline()
    {
        // `x => Status.Active` — the body is a static member access (receiver `Status`
        // is a type), so no link chops and the whole lambda renders on one line.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => Status.Active""");

        Assert
            .Equal(
                "x => Status.Active",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }

    // The header ends at the lambda's own arrow, not at an `=>` before it in a default value
    // or an attribute's string; the cut there broke the lambda and the file was refused.
    [Theory]
    [InlineData(
        "(string separator = \" => \") => separator",
        "(string separator = \" => \") => separator")]
    [InlineData(
        "[Description(\"a => b\")] (int x) => x",
        "[Description(\"a => b\")] (int x) => x")]
    public void The_Header_Ends_At_The_Lambdas_Own_Arrow(
        string lambda,
        string expected)
        => Assert
            .Equal(
                expected,
                Render(
                    lambda));

    private string Render(
        string lambda)
        => _renderer
            .Render(
                LambdaVisitor
                    .Build(
                        (LambdaExpressionSyntax)SyntaxFactory
                            .ParseExpression(
                                lambda)));

    [Fact]
    public void Two_Operator_Binary_Body_Chops_Per_Operand()
    {
        // `x => x.Count > 0 && x.IsActive && x.Name != null` — the chain starts after the
        // arrow and breaks one operand per line with the operator first, one level in from
        // the lambda's line. The single-operator `>`/`!=` operands stay whole; the one-link
        // accessor operand chops as a value link does.
        var simpleLambdaExpressionSyntax
            = (SimpleLambdaExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x => x.Count > 0 && x.IsActive && x.Name != null""");

        Assert
            .Equal(
                "x => x.Count > 0\n"
                    + "    && x\n"
                    + "        .IsActive\n"
                    + "    && x.Name != null",
                _renderer
                    .Render(
                        LambdaVisitor
                            .Build(
                                simpleLambdaExpressionSyntax)));
    }
}
