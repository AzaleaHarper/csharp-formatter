using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class TargetTypedDefaultRewriterTests
{
    [Fact]
    public void Folds_A_Field_Initializer_When_The_Type_Matches()
    {
        // Fields are in scope too — `string _s = default(string)` → `default`.
        var output
            = Rewrite(
                "class C { private string _s = default(string); }");

        Assert
            .Contains(
                "= default;",
                output);

        Assert
            .DoesNotContain(
                "default(string)",
                output);
    }

    [Fact]
    public void Folds_A_Generic_Local_When_The_Type_Matches()
    {
        // List<int> x = default(List<int>) — default type == declared type → fold to default.
        var output
            = Rewrite(
                """using System.Collections.Generic; class C { void M() { List<int> x = default(List<int>); } }""");

        Assert
            .Contains(
                "List<int> x = default;",
                output);

        Assert
            .DoesNotContain(
                "default(List<int>)",
                output);
    }

    [Fact]
    public void Folds_A_Primitive_Local_When_The_Type_Matches()
    {
        // int x = default(int) — default type == declared type → fold to bare default.
        var output
            = Rewrite(
                "class C { void M() { int x = default(int); } }");

        Assert
            .Contains(
                "int x = default;",
                output);

        Assert
            .DoesNotContain(
                "default(int)",
                output);
    }

    [Fact]
    public void Keeps_A_Declaration_Whose_Declared_Type_Is_A_Wider_Reference_Type()
    {
        // object o = default(int) — declared object != int; bare default would be null,
        // not boxed 0. Keep the explicit default(int).
        Assert
            .Contains(
                "default(int)",
                Rewrite(
                    "class C { void M() { object o = default(int); } }"));
    }

    [Fact]
    public void Keeps_A_Nullable_Declaration()
    {
        // int? x = default(int) — declared int? != int; the symbols differ, so the
        // equality guard rejects it. Keep the explicit default(int).
        Assert
            .Contains(
                "default(int)",
                Rewrite(
                    "class C { void M() { int? x = default(int); } }"));
    }

    [Fact]
    public void Keeps_A_Var_Declaration()
    {
        // var x = default(int) — `var` is not a type to prove equality against, and
        // `var x = default` would not compile (CS8716). Keep the explicit default(int).
        var output
            = Rewrite(
                "class C { void M() { var x = default(int); } }");

        Assert
            .Contains(
                "var x = default(int)",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new TargetTypedDefaultRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
