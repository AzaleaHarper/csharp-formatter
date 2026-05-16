using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CaseBodyBraceRewriterTests
{
    [Fact]
    public void Wraps_Bare_Case_Body_In_Block()
    {
        const string input = """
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
        SwitchStatementSyntax @switch = RewriteAndGetSwitch(input);

        foreach (SwitchSectionSyntax section in @switch.Sections)
        {
            Assert.Single(section.Statements);
            Assert.IsType<BlockSyntax>(section.Statements[0]);
        }
    }

    [Fact]
    public void Leaves_Already_Braced_Case_Body_Alone()
    {
        const string input = """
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
        SwitchStatementSyntax @switch = RewriteAndGetSwitch(input);
        Assert.Single(@switch.Sections[0].Statements);
        Assert.IsType<BlockSyntax>(@switch.Sections[0].Statements[0]);
        // Not double-wrapped.
        var block = (BlockSyntax)@switch.Sections[0].Statements[0];
        Assert.IsType<BreakStatementSyntax>(block.Statements[0]);
    }

    [Fact]
    public void Leaves_Switch_With_Cross_Section_Local_Unwrapped()
    {
        // C# switch sections share ONE declaration space: a local declared in
        // `case 1:` is legally visible in `case 2:`. Wrapping each section in its
        // own `{ }` would make `msg` section-private and produce CS0103. The
        // rewriter must detect cross-section scope and leave the WHOLE switch bare.
        const string input = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string msg = "one";
                            G(msg);
                            break;
                        case 2:
                            G(msg);
                            break;
                    }
                }
                void G(string s) { }
            }
            """;
        SwitchStatementSyntax @switch = RewriteAndGetSwitch(input);

        // No section was wrapped — every section keeps its bare statement list.
        foreach (SwitchSectionSyntax section in @switch.Sections)
        {
            Assert.False(
                section.Statements is [BlockSyntax],
                "cross-section-scope switch must not be brace-wrapped");
        }
    }

    [Fact]
    public void Wraps_Switch_Whose_Locals_Stay_Within_Their_Section()
    {
        // A local declared and used only inside its own section is safe to wrap.
        const string input = """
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
        SwitchStatementSyntax @switch = RewriteAndGetSwitch(input);

        foreach (SwitchSectionSyntax section in @switch.Sections)
        {
            Assert.Single(section.Statements);
            Assert.IsType<BlockSyntax>(section.Statements[0]);
        }
    }

    private static SwitchStatementSyntax RewriteAndGetSwitch(string source)
    {
        SyntaxNode rewritten = new CaseBodyBraceRewriter()
            .Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!;
        return rewritten.DescendantNodes().OfType<SwitchStatementSyntax>().Single();
    }
}
