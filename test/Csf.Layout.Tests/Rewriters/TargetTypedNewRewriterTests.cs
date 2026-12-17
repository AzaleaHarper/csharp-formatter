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

    [Theory]
    [InlineData("n.Next = null;")]
    [InlineData("Node? other; other = n;")]
    [InlineData("Use(n);")]
    [InlineData("var pair = (n, 1);")]
    [InlineData("(Node? a, int b) = (n, 1);")]
    [InlineData("System.Func<Node> get = () => n;")]
    [InlineData("var negated = -n;")]
    [InlineData("var after = n!;")]
    public void Folds_A_Var_Local_The_Code_Only_Reads(
        string read)
    {
        // Each use reads `n` (or writes a member of the object it holds): a non-nullable
        // `Node n` declares the same local for all of them.
        var output
            = Rewrite(
                $$"""
                  #nullable enable
                  class Node
                  {
                      public Node? Next;
                      public static Node operator -(Node node) => node;
                      static void Use(Node node) { }
                      void M()
                      {
                          var n = new Node();
                          {{read}}
                      }
                  }
                  """);

        Assert
            .Contains(
                "Node n = new();",
                output);
    }

    [Fact]
    public void Folds_A_Var_Local_When_Only_Another_Local_Of_Its_Name_Is_Written()
    {
        // The `n` the second block writes is that block's own local, and the local
        // function writes its parameter: neither is the `n` the first block declares.
        var output
            = Rewrite(
                """
                #nullable enable
                class Node
                {
                    void M()
                    {
                        {
                            var n = new Node();
                        }

                        {
                            Node? n = null;
                            n = new Node();
                        }

                        void Local(Node? n) => n = null;
                    }
                }
                """);

        Assert
            .Contains(
                "Node n = new();",
                output);
    }

    [Fact]
    public void Folds_A_Var_Struct_Local_Written_After_Its_Declaration()
    {
        // `var` declares exactly a struct type, so the explicit form declares the same local.
        var output
            = Rewrite(
                """
                #nullable enable
                struct Point
                {
                    void M()
                    {
                        var p = new Point();
                        p = default;
                    }
                }
                """);

        Assert
            .Contains(
                "Point p = new();",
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

    [Fact]
    public void Keeps_Var_On_A_For_Loop_Variable_The_Loop_Advances()
    {
        var output
            = Rewrite(
                """
                #nullable enable
                class Node
                {
                    public Node? Parent;
                    void M()
                    {
                        for (var n = new Node(); n is not null; n = n.Parent) { }
                    }
                }
                """);

        Assert
            .Contains(
                "var n = new Node();",
                output);
    }

    [Theory]
    [InlineData("n = n.Next;")]
    [InlineData("(n) = n.Next;")]
    [InlineData("n ??= new Node();")]
    [InlineData("for (; n is not null; n = n.Next) { }")]
    [InlineData("System.Action clear = () => n = null;")]
    [InlineData("Set(ref n);")]
    [InlineData("Get(out n);")]
    [InlineData("(n, _) = (n.Next, 1);")]
    [InlineData("ref Node? alias = ref n;")]
    [InlineData("n++;")]
    [InlineData("--n;")]
    [InlineData("unsafe { var pointer = &n; }")]
    public void Keeps_Var_On_A_Local_Written_After_Its_Declaration(
        string write)
    {
        // `var n = new Node()` declares `Node? n` where nullable annotations are on;
        // `Node n = new()` would make each write below of a maybe-null value a CS8600
        // warning, an error under TreatWarningsAsErrors.
        var output
            = Rewrite(
                $$"""
                  #nullable enable
                  class Node
                  {
                      public Node? Next;
                      public static Node? operator ++(Node? node) => node?.Next;
                      public static Node? operator --(Node? node) => node?.Next;
                      static void Set(ref Node? node) => node = null;
                      static void Get(out Node? node) => node = null;
                      void M()
                      {
                          var n = new Node();
                          {{write}}
                      }
                  }
                  """);

        Assert
            .Contains(
                "var n = new Node();",
                output);
    }

    [Fact]
    public void Keeps_Var_On_A_Top_Level_Local_A_Later_Statement_Writes()
    {
        // A top-level statement's local is in scope in every later top-level statement.
        var output
            = Rewrite(
                """
                #nullable enable
                var n = new Node();
                n = n.Next;
                class Node
                {
                    public Node? Next;
                }
                """);

        Assert
            .Contains(
                "var n = new Node();",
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
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
