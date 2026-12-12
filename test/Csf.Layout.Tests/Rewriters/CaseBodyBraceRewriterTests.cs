using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CaseBodyBraceRewriterTests
{
    private static System.Collections.Generic.IReadOnlyList<MetadataReference>
        PlatformReferences
    {
        get
        {
            var trustedPlatformAssemblies
                = (string)AppContext
                    .GetData(
                        "TRUSTED_PLATFORM_ASSEMBLIES")!;

            return trustedPlatformAssemblies
                .Split(
                    System
                        .IO
                        .Path
                        .PathSeparator)
                .Select(
                    path =>
                        (MetadataReference)MetadataReference
                            .CreateFromFile(
                                path))
                .ToList();
        }
    }

    [Fact]
    public void Hoists_Explicitly_Typed_Cross_Section_Local_And_Wraps_Sections()
    {
        // `msg` is declared in `case 1:` and referenced in `case 2:` —
        // cross-section scope. It is an explicitly-typed single-variable local,
        // so it is HOISTABLE: the rewriter lifts `string msg;` above the switch,
        // rewrites the origin to an assignment, and braces every section. The
        // result must still compile (no CS0103).
        const string input
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string msg = "one";
                            return msg;
                        case 2:
                            msg = "two";
                            return msg;
                        default:
                            return "other";
                    }
                }
            }
            """;

        var syntaxNode
            = Rewrite(
                input);

        var switchStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<SwitchStatementSyntax>()
                .Single();

        // Every section is now brace-wrapped.
        foreach (SwitchSectionSyntax section in switchStatementSyntax
                .Sections)
        {
            Assert
                .True(
                    section
                        .Statements is [
                        BlockSyntax
                    ],
                    "after hoisting, every section must be brace-wrapped");
        }

        // `string msg;` was hoisted to a sibling immediately before the switch.
        var methodDeclarationSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(
                    m =>
                        m.Identifier.ValueText == "F");

        var bodyStatements
            = methodDeclarationSyntax
                .Body!
                .Statements;

        Assert
            .Equal(
                2,
                bodyStatements.Count);

        var localDeclarationStatementSyntax
            = Assert
                .IsType<LocalDeclarationStatementSyntax>(
                    bodyStatements[0]);

        Assert
            .Equal(
                "string",
                localDeclarationStatementSyntax
                    .Declaration
                    .Type
                    .ToString());

        Assert
            .Equal(
                "msg",
                localDeclarationStatementSyntax
                    .Declaration
                    .Variables
                    .Single()
                    .Identifier
                    .ValueText);

        Assert
            .Null(
                localDeclarationStatementSyntax
                    .Declaration
                    .Variables
                    .Single()
                    .Initializer);

        Assert
            .IsType<SwitchStatementSyntax>(
                bodyStatements[1]);

        // The origin declaration became a plain assignment `msg = "one";`.
        var blockSyntax
            = (BlockSyntax)switchStatementSyntax
                .Sections[0]
                .Statements[0];

        var expressionStatementSyntax
            = Assert
                .IsType<ExpressionStatementSyntax>(
                    blockSyntax
                        .Statements[0]);

        Assert
            .IsType<AssignmentExpressionSyntax>(
                expressionStatementSyntax.Expression);

        AssertCompiles(
            syntaxNode);
    }

    private static SyntaxNode Rewrite(
        string source)
        => new CaseBodyBraceRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot());

    /// <summary>
    /// Asserts the rewritten tree compiles with no errors — in particular no CS0103
    /// (name does not exist), which is exactly what an unsafe per-section brace
    /// would produce for a cross-section local.
    /// </summary>
    private static void AssertCompiles(
        SyntaxNode root)
    {
        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    "CaseBodyBraceTests",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                root
                                    .NormalizeWhitespace()
                                    .ToFullString())
                    ],
                    PlatformReferences,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var errors
            = cSharpCompilation
                .GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToList();

        Assert
            .True(
                errors.Count == 0,
                "rewritten code must compile; errors: "
                    + string
                        .Join(
                            "; ",
                            errors
                                .Select(d => d.ToString())));
    }

    [Fact]
    public void Leaves_Already_Braced_Case_Body_Alone()
    {
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                        {
                            break;
                        }
                    }
                }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        Assert
            .Single(
                switchStatementSyntax.Sections[0].Statements);

        Assert
            .IsType<BlockSyntax>(
                switchStatementSyntax
                    .Sections[0]
                    .Statements[0]);

        // Not double-wrapped.
        var blockSyntax
            = (BlockSyntax)switchStatementSyntax
                .Sections[0]
                .Statements[0];

        Assert
            .IsType<BreakStatementSyntax>(
                blockSyntax
                    .Statements[0]);
    }

    private static SwitchStatementSyntax RewriteAndGetSwitch(
        string source)
        => Rewrite(
            source)
            .DescendantNodes()
            .OfType<SwitchStatementSyntax>()
            .Single();

    [Fact]
    public void Leaves_Switch_With_Shared_Var_Local_Unwrapped()
    {
        // `acc` crosses sections but is declared with `var`, which is NOT
        // hoistable (a hoisted `var acc;` is illegal — no initializer to infer
        // from). The rewriter falls back to leaving the whole switch bare.
        const string input
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            var acc = "one";
                            return acc;
                        case 2:
                            acc = "two";
                            return acc;
                        default:
                            return "other";
                    }
                }
            }
            """;

        var syntaxNode
            = Rewrite(
                input);

        var switchStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<SwitchStatementSyntax>()
                .Single();

        // No section was wrapped — every section keeps its bare statement list.
        foreach (SwitchSectionSyntax section in switchStatementSyntax
                .Sections)
        {
            Assert
                .False(
                    section
                        .Statements is [
                        BlockSyntax
                    ],
                    "shared var local is not hoistable — switch must stay bare");
        }

        // Nothing was hoisted above the switch.
        var methodDeclarationSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(
                    m =>
                        m.Identifier.ValueText == "F");

        Assert
            .Single(
                methodDeclarationSyntax.Body!.Statements);

        Assert
            .IsType<SwitchStatementSyntax>(
                methodDeclarationSyntax
                    .Body
                    .Statements[0]);

        AssertCompiles(
            syntaxNode);
    }

    [Fact]
    public void Wraps_Bare_Case_Body_In_Block()
    {
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            G();
                            break;
                        default:
                            break;
                    }
                }
                void G() { }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        foreach (SwitchSectionSyntax section in switchStatementSyntax
                .Sections)
        {
            Assert
                .Single(
                    section.Statements);

            Assert
                .IsType<BlockSyntax>(
                    section
                        .Statements[0]);
        }
    }

    [Fact]
    public void Wraps_Switch_Whose_Locals_Stay_Within_Their_Section()
    {
        // A local declared and used only inside its own section is safe to wrap.
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string a = "one";
                            G(a);
                            break;
                        case 2:
                            string b = "two";
                            G(b);
                            break;
                    }
                }
                void G(string s) { }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        foreach (SwitchSectionSyntax section in switchStatementSyntax
                .Sections)
        {
            Assert
                .Single(
                    section.Statements);

            Assert
                .IsType<BlockSyntax>(
                    section
                        .Statements[0]);
        }
    }
}
