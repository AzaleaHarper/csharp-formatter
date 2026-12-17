using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NullCheckToPatternRewriterTests
{
    [Fact]
    public void Equals_Null_Still_Converts_When_Not_Pattern_Disallowed()
    {
        // `is null` is the constant pattern (C# 7) — always emitted, even below C# 9.
        Assert
            .Contains(
                "s is null",
                Rewrite(
                    notPatternAllowed: false,
                    source: "class C { bool F(string s) { return s == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Leaves_A_Comparison_Of_A_Dynamic_Operand_Alone()
    {
        // `d == null` binds at run time and calls the runtime type's `==`, if it has one.
        Assert
            .Contains(
                "d == null",
                Rewrite(
                    "class C { bool F(dynamic d) { return d == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Leaves_A_Comparison_On_A_Partial_Type_Of_A_One_File_Compilation_Alone()
    {
        // The compilation holds one file, so another part of Split, with an `==`, may exist.
        Assert
            .Contains(
                "s != null",
                Rewrite(
                    "partial class Split { } class C { bool F(Split s) { return s != null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Leaves_A_Comparison_On_A_Type_Parameter_Whose_Constraint_Does_Not_Resolve_Alone()
    {
        // `t == null` on a T constrained to a class looks for `==` in that class: Resource is
        // declared elsewhere, and its operator would be called.
        Assert
            .Contains(
                "t == null",
                Rewrite(
                    "class C { bool F<T>(T t) where T : Resource { return t == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Leaves_A_Comparison_Whose_Operand_Type_Derives_From_A_Type_That_Does_Not_Resolve_Alone()
    {
        // Lookup for `==` includes the base classes, and Resource is declared elsewhere.
        Assert
            .Contains(
                "d == null",
                Rewrite(
                    "class Derived : Resource { } class C { bool F(Derived d) { return d == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Theory]
    [InlineData(
        "class C { bool F(Handle h) { return h == null; } }",
        "h == null")]
    [InlineData(
        "class C { bool F(Handle h) { return null != h; } }",
        "null != h")]
    [InlineData(
        "class C { bool F(Box b) { return b.Handle == null; } }",
        "b.Handle == null")]
    public void Leaves_A_Comparison_Whose_Operand_Type_Does_Not_Resolve_Alone(
        string source,
        string kept)
    {
        // Handle and Box are declared in files this compilation does not hold, as in a
        // one-file compilation: Handle's `==` may be user-defined, and then `h == null`
        // calls it while `h is null` would not.
        Assert
            .Contains(
                kept,
                Rewrite(
                    source),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Leaves_User_Defined_Equality_Operator_Alone()
    {
        // O overloads `operator ==`; `o == null` calls it — NOT a null pattern.
        const string source
            = """
            class O
            {
                public static bool operator ==(O a, O b) => false;
                public static bool operator !=(O a, O b) => true;
                public override bool Equals(object o) => false;
                public override int GetHashCode() => 0;
                bool F(O o) { return o == null; }
            }
            """;

        Assert
            .Contains(
                "o == null",
                Rewrite(
                    source),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Not_Equals_Null_Stays_When_Not_Pattern_Disallowed()
    {
        // `x is not null` needs the C# 9 negated pattern (CS8370 below it); the `!=`
        // comparison is left untouched when not-pattern is disallowed.
        Assert
            .Contains(
                "s != null",
                Rewrite(
                    notPatternAllowed: false,
                    source: "class C { bool F(string s) { return s != null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Rewrites_A_Comparison_On_A_Resolved_Class_Without_An_Operator()
    {
        Assert
            .Contains(
                "p is null",
                Rewrite(
                    "class Plain { } class C { bool F(Plain p) { return p == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Rewrites_A_Comparison_On_A_Type_Parameter_Constrained_To_A_Resolved_Class_Without_An_Operator()
    {
        Assert
            .Contains(
                "t is null",
                Rewrite(
                    "class Plain { } class C { bool F<T>(T t) where T : Plain { return t == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Rewrites_Equals_Null_To_Is_Null()
    {
        Assert
            .Contains(
                "s is null",
                Rewrite(
                    "class C { bool F(string s) { return s == null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Rewrites_Not_Equals_Null_To_Is_Not_Null()
    {
        Assert
            .Contains(
                "s is not null",
                Rewrite(
                    "class C { bool F(string s) { return s != null; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    [Fact]
    public void Rewrites_Null_On_The_Left_To_Is_Null()
    {
        Assert
            .Contains(
                "s is null",
                Rewrite(
                    "class C { bool F(string s) { return null == s; } }"),
                System
                    .StringComparison
                    .Ordinal);
    }

    private static string Rewrite(
        string source)
        => Rewrite(
            notPatternAllowed: true,
            source: source);

    private static string Rewrite(
        bool notPatternAllowed,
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

        return new NullCheckToPatternRewriter(
            semanticModel,
            notPatternAllowed)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
