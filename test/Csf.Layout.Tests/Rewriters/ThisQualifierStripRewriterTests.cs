using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ThisQualifierStripRewriterTests
{
    [Fact]
    public void Keeps_This_When_Local_Shadows_The_Field()
    {
        // The local `value` shadows the field; `this.value` is required.
        const string source
            = """
            class C
            {
                private int value;
                int F() { int value = 3; return this.value + value; }
            }
            """;

        Assert
            .Contains(
                "this.value",
                Rewrite(
                    source));
    }

    [Fact]
    public void Keeps_This_When_Parameter_Shadows_The_Field()
    {
        // The ctor parameter `_x` shadows the field; `this._x` is required.
        const string source
            = """
            class C
            {
                private int _x;
                public C(int _x) { this._x = _x; }
            }
            """;

        Assert
            .Contains(
                "this._x",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_This_Indexer_Access_Alone()
    {
        // `this[0]` is element access, not a redundant member qualifier.
        const string source
            = """
            class C
            {
                int this[int i] => i;
                int F() { return this[0]; }
            }
            """;

        Assert
            .Contains(
                "this[0]",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_This_Passed_As_Argument_Alone()
    {
        // Bare `this` (not a member access) must never be touched.
        const string source
            = """
            class C
            {
                void Use(C c) { }
                void F() { Use(this); }
            }
            """;

        Assert
            .Contains(
                "Use(this)",
                Rewrite(
                    source));
    }

    [Fact]
    public void Strips_Redundant_This()
    {
        const string source
            = """
            class C
            {
                private int _x;
                int F() { return this._x; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "return _x;",
                output);

        Assert
            .DoesNotContain(
                "this._x",
                output);
    }

    [Fact]
    public void Strips_Redundant_This_On_Method_Call()
    {
        const string source
            = """
            class C
            {
                void Helper() { }
                void F() { this.Helper(); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "Helper();",
                output);

        Assert
            .DoesNotContain(
                "this.Helper",
                output);
    }

    [Fact]
    public void Strips_Redundant_This_On_Property()
    {
        const string source
            = """
            class C
            {
                int Value { get; set; }
                int F() { return this.Value; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "return Value;",
                output);

        Assert
            .DoesNotContain(
                "this.Value",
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

        return new ThisQualifierStripRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
