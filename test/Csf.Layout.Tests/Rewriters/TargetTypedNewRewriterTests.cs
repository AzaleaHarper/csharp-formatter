using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class TargetTypedNewRewriterTests
{
    [Fact]
    public void Folds_A_Field_Initializer_When_The_Type_Matches()
    {
        // Fields are in scope too — `List<int> _items = new List<int>()` → `new()`.
        var output
            = Rewrite(
                """using System.Collections.Generic; class C { private List<int> _items = new List<int>(); }""");

        Assert
            .Contains(
                "= new()",
                output);

        Assert
            .DoesNotContain(
                "new List<int>()",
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

        return new TargetTypedNewRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Folds_A_Generic_Local_When_The_Type_Matches()
    {
        // List<int> x = new List<int>() — created type == declared type → fold to new().
        var output
            = Rewrite(
                """using System.Collections.Generic; class C { void M() { List<int> x = new List<int>(); } }""");

        Assert
            .Contains(
                "List<int> x = new();",
                output);

        Assert
            .DoesNotContain(
                "new List<int>()",
                output);
    }

    [Fact]
    public void Folds_An_Implicitly_Typed_Local()
    {
        // var x = new C() — csf's house style is `C x = new()`: `var` infers exactly the
        // created type, so the type moves onto the declaration and the creation drops it.
        var output
            = Rewrite(
                "class C { void M() { var x = new C(); } }");

        Assert
            .Contains(
                "new()",
                output);

        Assert
            .DoesNotContain(
                "var",
                output);

        Assert
            .DoesNotContain(
                "new C()",
                output);
    }

    [Fact]
    public void Folds_And_Preserves_Constructor_Arguments()
    {
        // StringBuilder sb = new StringBuilder(16) → new(16): the argument list carries over.
        var output
            = Rewrite(
                """using System.Text; class C { void M() { StringBuilder sb = new StringBuilder(16); } }""");

        Assert
            .Contains(
                "new(16)",
                output);

        Assert
            .DoesNotContain(
                "new StringBuilder(16)",
                output);
    }

    [Fact]
    public void Keeps_A_Creation_Of_A_Derived_Type()
    {
        // Base b = new Derived() — created Derived != declared Base; new() would build a
        // Base, a different object. Keep the explicit creation.
        Assert
            .Contains(
                "new Derived()",
                Rewrite(
                    """class C { class Base { } class Derived : Base { } void M() { Base b = new Derived(); } }"""));
    }

    [Fact]
    public void Keeps_A_Creation_Whose_Declared_Type_Is_An_Interface()
    {
        // IList<int> x = new List<int>() — new() would target-type to the interface
        // IList<int>, which has no constructor (CS0144). Keep the explicit creation.
        Assert
            .Contains(
                "new List<int>()",
                Rewrite(
                    """using System.Collections.Generic; class C { void M() { IList<int> x = new List<int>(); } }"""));
    }

    [Fact]
    public void Keeps_A_Var_Whose_Initializer_Is_Not_An_Object_Creation()
    {
        // var n = M() — the initializer is not `new T()`, so there is no explicit type to
        // move onto the declaration; `var` must stay.
        Assert
            .Contains(
                "var",
                Rewrite(
                    "class C { int M() => 1; void X() { var n = M(); } }"));
    }
}
