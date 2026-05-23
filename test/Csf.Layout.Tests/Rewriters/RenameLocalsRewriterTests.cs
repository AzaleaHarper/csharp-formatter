using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class RenameLocalsRewriterTests
{
    [Fact]
    public void Does_Not_Collide_With_An_In_Scope_Parameter()
    {
        // A parameter named `stringBuilder` already occupies the target name —
        // skip the rename rather than shadow it.
        const string source
            = """
            class C
            {
                void F(System.Text.StringBuilder stringBuilder)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append("a");
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "var sb = ",
            output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        return new RenameLocalsRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Does_Not_Rename_Local_Referenced_In_Disabled_Branch()
    {
        // A reference inside an inactive #if is DisabledTextTrivia — invisible to the
        // per-file walk. Renaming the local updates the active references but not the
        // hidden one, so the build breaks under the symbol set that activates that branch
        // (Serilog MessageTemplateTextFormatter, CS0103). Leave the local alone.
        const string source
            = """
            class Widget { public int Value; }
            class C
            {
                void F(object token)
                {
                    var w = (Widget)token;
                    System.Console.WriteLine(w.Value);
            #if FEATURE
                    System.Console.WriteLine(w.Value);
            #endif
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "var w = ",
            output);

        Assert.DoesNotContain(
            "widget",
            output);
    }

    [Fact]
    public void Does_Not_Rename_Onto_A_Name_Held_By_A_Rejected_Candidate()
    {
        // `Apple a` wants to rename to `apple`, but the parameter `apple`
        // reserves that name — so `a` is REJECTED and keeps the name `a`.
        // `A x` wants to rename to `a`. Because `a` is still occupied (its own
        // rename was rejected), `x` must NOT rename onto it — that would create
        // two locals named `a` in the same scope (uncompilable).
        const string source
            = """
            class Apple { }
            class A { }
            class C
            {
                void M(Apple apple)
                {
                    Apple a = new Apple();
                    A x = new A();
                    System.Console.WriteLine(apple);
                    System.Console.WriteLine(a);
                    System.Console.WriteLine(x);
                }
            }
            """;

        var output
            = Rewrite(
                source);

        // `x` must keep its name — renaming to `a` would collide with the
        // still-present local `a`.
        Assert.Contains(
            "A x = new A();",
            output);

        // `a` keeps its name (its rename was rejected by the parameter).
        Assert.Contains(
            "Apple a = new Apple();",
            output);
    }

    [Fact]
    public void Leaves_Local_Already_Correctly_Named_Alone()
    {
        const string source
            = """
            class C
            {
                int F()
                {
                    var stringBuilder = new System.Text.StringBuilder();
                    return stringBuilder.Length;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "var stringBuilder = ",
            output);
    }

    [Fact]
    public void Leaves_Method_Parameter_Untouched()
    {
        // Parameters are not locals — RenameLocalsRewriter only touches
        // local-declaration statements.
        const string source
            = """
            class C
            {
                int F(System.Text.StringBuilder b)
                {
                    return b.Length;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "System.Text.StringBuilder b",
            output);

        Assert.DoesNotContain(
            "stringBuilder",
            output);
    }

    [Fact]
    public void Renames_Local_To_CamelCase_Of_Type()
    {
        const string source
            = """
            class C
            {
                int F()
                {
                    var x = new System.Text.StringBuilder();
                    x.Append("a");
                    return x.Length;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "var stringBuilder = new System.Text.StringBuilder();",
            output);

        Assert.Contains(
            "stringBuilder.Append",
            output);

        Assert.Contains(
            "stringBuilder.Length",
            output);

        Assert.DoesNotContain(
            " x ",
            output);
    }

    [Fact]
    public void Skips_When_A_Same_Type_Local_Already_Exists_In_Scope()
    {
        // Two StringBuilders in one method — renaming both to `stringBuilder`
        // would collide, so the author's role-qualified names are kept.
        const string source
            = """
            class C
            {
                void F()
                {
                    var source = new System.Text.StringBuilder();
                    var target = new System.Text.StringBuilder();
                    target.Append(source.ToString());
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "var source = ",
            output);

        Assert.Contains(
            "var target = ",
            output);
    }
}
