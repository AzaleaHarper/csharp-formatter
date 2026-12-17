using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class MemberReorderPreprocessorTests
{
    [Fact]
    public void ReorderMembers_Leaves_A_Class_With_A_Region_In_Source_Order()
    {
        // Z then A — alphabetical reorder would swap them. The #region pair
        // would break if the swap proceeded.
        const string source
            = """
            namespace N;
            public class C
            {
                #region region-a
                public void Z() { }
                #endregion
                public void A() { }
            }
            """;

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var rewritten
            = new MemberReorderRewriter()
                .Visit(
                    syntaxTree
                        .GetRoot())
                .ToFullString();

        // Source order is preserved: Z still appears before A.
        var indexOfZ
            = rewritten
                .IndexOf(
                    "void Z(",
                    StringComparison.Ordinal);

        var indexOfA
            = rewritten
                .IndexOf(
                    "void A(",
                    StringComparison.Ordinal);

        Assert
            .True(
                indexOfZ > 0,
                "Z declaration missing from output");

        Assert
            .True(
                indexOfA > 0,
                "A declaration missing from output");

        Assert
            .True(
                indexOfZ < indexOfA,
                "members were reordered despite #region");

        // Re-parse: no syntax errors after the rewrite.
        var rewrittenDiagnostics
            = CSharpSyntaxTree
                .ParseText(
                    rewritten)
                .GetDiagnostics();

        Assert
            .Empty(
                rewrittenDiagnostics);
    }
}
