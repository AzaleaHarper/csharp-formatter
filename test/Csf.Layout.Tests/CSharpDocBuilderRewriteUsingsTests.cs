using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public sealed class CSharpDocBuilderRewriteUsingsTests
{
    [Fact]
    public void Rewrite_With_Sort_System_First_Disabled_Does_Not_Hoist_System()
    {
        var root
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    "using Zebra;\nusing System;\nusing Apple;\nclass C { }\n")
                .GetRoot();

        var rewritten
            = CSharpDocBuilder
                .Rewrite(
                    root,
                    model: null,
                    sortSystemDirectivesFirst: false);

        var names
            = rewritten
                .Usings
                .Select(
                    u => u
                        .Name!
                        .ToString())
                .ToArray();

        Assert
            .Equal(
                [
                    "Apple",
                    "System",
                    "Zebra"
                ],
                names);
    }
}
