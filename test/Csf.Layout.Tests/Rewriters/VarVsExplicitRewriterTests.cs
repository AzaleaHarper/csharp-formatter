using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class VarVsExplicitRewriterTests
{
    [Fact]
    public void Converts_Explicit_Generic_Type_That_Matches()
    {
        const string source
            = """
            class C
            {
                void F()
                {
                    System.Collections.Generic.List<int> xs =
                        new System.Collections.Generic.List<int>();
                }
            }
            """;

        Assert
            .Contains(
                "var xs =",
                Rewrite(
                    source));
    }

    [Fact]
    public void DoesNotConvertSpanInitializedByImplicitStackallocToVar()
    {
        // `stackalloc[] { 1, 2, 3 }` is target-typed: with `Span<int>` it is a Span;
        // without a target it falls back to `int*`, which needs `unsafe`.
        const string source
            = """
            class C
            {
                void F()
                {
                    System.Span<int> spans = stackalloc[] { 1, 2, 3 };
                }
            }
            """;

        Assert
            .Contains(
                "Span<int> spans =",
                Rewrite(
                    source));
    }

    [Fact]
    public void DoesNotConvertSpanInitializedByStackallocToVar()
    {
        // A bare `stackalloc int[N]` is target-typed: assigned to `Span<int>` it
        // produces a Span; assigned to `var` it falls back to `int*`, which needs
        // an `unsafe` context (CS0214).
        const string source
            = """
            class C
            {
                void F()
                {
                    System.Span<int> bytes = stackalloc int[10];
                }
            }
            """;

        Assert
            .Contains(
                "Span<int> bytes =",
                Rewrite(
                    source));
    }

    [Fact]
    public void Does_Not_Convert_When_Nullable_Annotation_Differs_From_Initializer()
    {
        // The declared element type is nullable (`string?[]`) but the initializer's
        // type is non-nullable (`string[]`). `var` would infer the non-nullable
        // initializer type, dropping the author's deliberate nullable intent — a
        // later `result[i] = null` would then fail (CS8625). Keep it explicit.
        const string source
            = """
            #nullable enable
            class C
            {
                string?[] F(string[] items)
                {
                    string?[] result = items;
                    return result;
                }
            }
            """;

        Assert
            .Contains(
                "string?[] result =",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_Explicit_Type_When_Widening_To_Interface()
    {
        // List<int> assigned to IEnumerable<int> — the widening is intentional.
        const string source
            = """
            class C
            {
                void F()
                {
                    System.Collections.Generic.IEnumerable<int> xs =
                        new System.Collections.Generic.List<int>();
                }
            }
            """;

        Assert
            .Contains(
                "IEnumerable<int> xs",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_Explicit_Type_When_Widening_To_Object()
    {
        Assert
            .Contains(
                "object o",
                Rewrite(
                    "class C { void F() { object o = \"hello\"; } }"));
    }

    [Fact]
    public void Leaves_Const_Local_Explicit()
    {
        // `const var Foo = "bar";` is invalid C# (CS0822) — a const local's
        // type must stay explicit.
        Assert
            .Contains(
                "const string Foo = \"bar\";",
                Rewrite(
                    "class C { void F() { const string Foo = \"bar\"; } }"));
    }

    [Fact]
    public void Leaves_Declaration_Without_Initializer_Alone()
    {
        Assert
            .Contains(
                "int x;",
                Rewrite(
                    "class C { void F() { int x; x = 1; } }"));
    }

    [Fact]
    public void Leaves_Foreach_Variable_Alone()
    {
        // The rewriter only touches local-declaration statements.
        Assert
            .Contains(
                "int i in xs",
                Rewrite(
                    "class C { void F(int[] xs) { foreach (int i in xs) { } } }"));
    }

    [Fact]
    public void Leaves_Multiple_Declarators_Alone()
    {
        Assert
            .Contains(
                "int a = 1, b = 2;",
                Rewrite(
                    "class C { void F() { int a = 1, b = 2; } }"));
    }

    [Fact]
    public void Leaves_Null_Initializer_Alone()
    {
        // `var s = null;` is illegal — the type is not inferable.
        Assert
            .Contains(
                "string s = null;",
                Rewrite(
                    "class C { void F() { string s = null; } }"));
    }

    [Fact]
    public void Leaves_Switch_Section_Declaration_Explicit()
    {
        // A local declared directly in a switch section must stay explicit so the
        // brace-and-hoist pass can still hoist it; `var` cannot be hoist-split.
        const string source
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string label = "one";
                            return label;
                        default:
                            return "x";
                    }
                }
            }
            """;

        Assert
            .Contains(
                "string label =",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Target_Typed_New_Alone()
    {
        // `var s = new();` is illegal — `new()` has no type without a target.
        Assert
            .Contains(
                "string s = new();",
                Rewrite(
                    "class C { void F() { string s = new(); } }"));
    }

    [Fact]
    public void Leaves_Var_As_Var()
    {
        Assert
            .Contains(
                "var x = 1;",
                Rewrite(
                    "class C { void F() { var x = 1; } }"));
    }

    [Fact]
    public void Uses_Var_When_Declared_Type_Matches_Initializer()
    {
        Assert
            .Contains(
                "var s = new string(' ', 1);",
                Rewrite(
                    "class C { void F() { string s = new string(' ', 1); } }"));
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

        return new VarVsExplicitRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
