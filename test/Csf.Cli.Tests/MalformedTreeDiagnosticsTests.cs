using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

public class MalformedTreeDiagnosticsTests
{
    [Theory]
    [InlineData(
        "class A { ;\n",
        "CS1513")]
    [InlineData(
        "#line frob\nclass A { }\n",
        "CS1576")]
    [InlineData(
        "#nullable frob\nclass A { }\n",
        "CS8637")]
    [InlineData(
        "class A { }\n#define X\n",
        "CS1032")]
    [InlineData(
        "#region open\nclass A { }\n",
        "CS1038")]
    [InlineData(
        "#if X\nclass A { }\n",
        "CS1027")]
    [InlineData(
        "class A { }\n#endif\n",
        "CS1028")]
    [InlineData(
        "#frob\nclass A { }\n",
        "CS1024")]
    public void A_Defect_In_Code_Or_Directive_Is_A_Malformed_Tree(
        string source,
        string expectedId)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        Assert
            .Contains(
                expectedId,
                MalformedTreeDiagnostics
                    .In(
                        syntaxTree)
                    .Select(
                        diagnostic => diagnostic
                            .Id));

        Assert
            .True(
                MalformedTreeDiagnostics
                    .AnyIn(
                        syntaxTree));
    }

    [Theory]
    [InlineData("class A { }\n#error not yet ported\n")]
    [InlineData("#if !LEGACY\n#error not yet ported\n#endif\nclass A { }\n")]
    [InlineData("class A { void M() {\n#error inside\n} }\n")]
    [InlineData("class A { }\n#error\n")]
    [InlineData("class A { }\n#warning hello\n")]
    [InlineData("#pragma frob bar\nclass A { }\n")]
    [InlineData("#pragma warning frobnicate\nclass A { }\n")]
    public void A_Directive_Message_Is_Not_A_Malformed_Tree(
        string source)
    {
        // #error reports CS1029 at Error severity although the tree is complete; #warning
        // and every #pragma misuse are warnings.
        Assert
            .Empty(
                MalformedTreeDiagnostics
                    .In(
                        CSharpSyntaxTree
                            .ParseText(
                                source)));
    }
}
