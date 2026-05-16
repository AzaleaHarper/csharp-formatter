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

    private static SwitchStatementSyntax RewriteAndGetSwitch(string source)
    {
        SyntaxNode rewritten = new CaseBodyBraceRewriter()
            .Visit(CSharpSyntaxTree.ParseText(source).GetRoot())!;
        return rewritten.DescendantNodes().OfType<SwitchStatementSyntax>().Single();
    }
}
