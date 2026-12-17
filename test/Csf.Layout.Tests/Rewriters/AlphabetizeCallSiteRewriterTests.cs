using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AlphabetizeCallSiteRewriterTests
{
    private const string Reader
        = "public sealed class Reader { private int _next; public int Next() => ++_next; }";

    [Fact]
    public void Does_Not_Sort_When_A_Positional_Follows_A_Named_Argument()
    {
        // `M(beta: 1, alpha: 2, gamma, delta: 4)` — the positional `gamma` is legal
        // only because every named argument before it sits in its natural position.
        // Sorting the named args would strand `gamma` after an out-of-position named
        // argument (CS8323, NSubstitute CastleDynamicProxyFactory). Leave it untouched.
        var source
            = "class C { void F(int gamma) { M(beta: 1, alpha: 2, gamma, delta: 4); } void M(int beta, int alpha, int gamma, int delta) { } }";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "M(beta: 1, alpha: 2, gamma, delta: 4)",
                output);
    }

    [Fact]
    public void Keeps_A_Leading_Positional_Pinned_When_Sorting_The_Named_Tail()
    {
        // The positional `y` leads at slot 0 (binds by index); the named tail sorts
        // alphabetically after it. A positional may precede named arguments, so sorting
        // the named tail is safe — only a positional FOLLOWING a named one is not.
        var source
            = "class C { void F(object x, object y, object z) { M(y, c: z, a: x); } void M(object p, object a, object c) { } }";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "M(y, a: x, c: z)",
                output);
    }

    [Fact]
    public void Keeps_Named_Constructor_Arguments_Ahead_Of_Attribute_Setters()
    {
        // C# requires an attribute's property settings after its constructor arguments
        // (CS1016): each group sorts on its own.
        const string source
            = """
            public sealed class TagAttribute : System.Attribute
            {
                public TagAttribute(string name, int weight = 0) { }
                public int Order { get; set; }
                public int Group { get; set; }
            }
            [Tag(weight: 2, name: "x", Order = 1, Group = 3)]
            public sealed class Tagged { }
            """;

        AssertContainsIgnoringWhitespace(
            "[Tag(name: \"x\", weight: 2, Group = 3, Order = 1)]",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_A_Call_With_A_Comment_Beside_An_Argument()
    {
        // The sort moves the arguments and leaves each comment on its line, beside the other one.
        const string source
            = """
            class C
            {
                static int Area(int width, int height) => width * height;

                int F()
                    => Area(
                        width: 3, // the wide side
                        height: 5); // the tall side
            }
            """;

        AssertContainsIgnoringWhitespace(
            """
            Area(
                width: 3, // the wide side
                height: 5); // the tall side
            """,
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_A_Property_Declared_Under_A_Conditional_Directive()
    {
        // Under the other symbols the property runs code.
        const string source
            = """
            public sealed class Box
            {
                public int Height { get; set; }
            #if LEGACY
                public int Width { get => 0; set { } }
            #else
                public int Width { get; set; }
            #endif
            }
            class C { Box F() => new Box { Width = 1, Height = 2 }; }
            """;

        AssertContainsIgnoringWhitespace(
            "new Box { Width = 1, Height = 2 }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_A_Virtual_Property_A_Derived_Type_Overrides()
    {
        // `with` on a base reference runs the derived record's init accessors, which set both
        // sides of the square: the last assignment wins.
        const string source
            = """
            public abstract record Shape { public virtual int Width { get; init; } public virtual int Height { get; init; } }
            public sealed record Square : Shape
            {
                public override int Width { get => base.Width; init { base.Width = value; base.Height = value; } }
                public override int Height { get => base.Height; init { base.Height = value; base.Width = value; } }
            }
            class C { Shape F(Shape shape) => shape with { Width = 3, Height = 5 }; }
            """;

        AssertContainsIgnoringWhitespace(
            "shape with { Width = 3, Height = 5 }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_An_Attribute_With_A_Comment_Among_Its_Arguments()
    {
        const string source
            = """
            class FeatureAttribute : System.Attribute
            {
                public int Width { get; set; }
                public int Height { get; set; }
            }

            [Feature(
                Width = 3, // the wide side
                Height = 5)]
            class C { }
            """;

        AssertContainsIgnoringWhitespace(
            """
            [Feature(
                Width = 3, // the wide side
                Height = 5)]
            """,
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_An_Indexer_Initializer()
    {
        // A dictionary keeps the order it is filled in: sorted, its keys enumerate in
        // another order.
        var source
            = """using System.Collections.Generic; class C { Dictionary<string, string> F() => new Dictionary<string, string> { ["Zone"] = "z", ["Accept"] = "a" }; }""";

        AssertContainsIgnoringWhitespace(
            "{ [\"Zone\"] = \"z\", [\"Accept\"] = \"a\" }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_An_Initializer_With_A_Comment_Beside_A_Member()
    {
        const string source
            = """
            class Size
            {
                public int Width { get; set; }
                public int Height { get; set; }
            }

            class C
            {
                Size F()
                    => new Size
                    {
                        Width = 3, // the wide side
                        Height = 5, // the tall side
                    };
            }
            """;

        AssertContainsIgnoringWhitespace(
            """
            Width = 3, // the wide side
            Height = 5, // the tall side
            """,
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_An_Initializer_With_A_Comment_Over_A_Member()
    {
        // A comment above an item may speak of it or head the items that follow; csf cannot tell
        // which, and either way the sort would leave it somewhere else.
        const string source
            = """
            class Size
            {
                public int Width { get; set; }
                public int Height { get; set; }
            }

            class C
            {
                Size F()
                    => new Size
                    {
                        Width = 3,
                        // what the frame leaves
                        Height = 5,
                    };
            }
            """;

        AssertContainsIgnoringWhitespace(
            """
            Width = 3,
            // what the frame leaves
            Height = 5,
            """,
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Attribute_Setters_That_Run_Code()
    {
        // The attribute runs its setters in the order written: Disabled's writes Enabled.
        const string source
            = """
            public sealed class FeatureAttribute : System.Attribute
            {
                public bool Enabled { get; set; } = true;
                public bool Disabled { get => !Enabled; set => Enabled = !value; }
            }
            [Feature(Enabled = false, Disabled = false)]
            public sealed class Toggle { }
            """;

        AssertContainsIgnoringWhitespace(
            "[Feature(Enabled = false, Disabled = false)]",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Initializer_Setters_That_Run_Code()
    {
        // Heading's init accessor writes into the page Pages holds: sorted, the heading goes
        // into the constructor's default page and Pages then replaces it.
        const string source
            = """
            using System.Collections.Generic;
            public sealed class Page { public string? Heading { get; set; } }
            public sealed class Form
            {
                public Form() { Pages = [new Page()]; }
                public List<Page> Pages { get; init; }
                public string? Heading { get => Pages[0].Heading; init => Pages[0].Heading = value; }
            }
            class C { Form F(Page page) => new Form { Pages = [page], Heading = "granted" }; }
            """;

        AssertContainsIgnoringWhitespace(
            "new Form { Pages = [page], Heading = \"granted\" }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Initializer_Values_That_Run_Code()
    {
        var source
            = Reader
                + " public sealed class Interval { public int End { get; set; } public int Start { get; set; } }"
                + " class C { Interval F(Reader reader) => new Interval { Start = reader.Next(), End = reader.Next() }; }";

        AssertContainsIgnoringWhitespace(
            "new Interval { Start = reader.Next(), End = reader.Next() }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Named_Arguments_An_Interpolated_String_Handler_Reads()
    {
        // C# requires each argument the handler reads to be written before the handler's own
        // (CS8950): sorted, `message` would come first and the call would no longer build.
        const string source
            = """
            using System.Runtime.CompilerServices;

            [InterpolatedStringHandler]
            ref struct ZoneHandler
            {
                public ZoneHandler(int literalLength, int formattedCount, int zone) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted<T>(T value) { }
            }

            class Log
            {
                static int Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message) => 0;
                int Run() => Write(zone: 7, message: $"at {2}");
            }
            """;

        AssertContainsIgnoringWhitespace(
            "Write(zone: 7, message: $\"at {2}\")",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Named_Arguments_That_Run_Code()
    {
        // C# evaluates arguments in the order written, named or not: sorted, the first
        // Next() would go to `a` and the second to `b`.
        var source
            = Reader
                + """ class C { static string Describe(int a, int b) => ""; string F(Reader reader) => Describe(b: reader.Next(), a: reader.Next()); }""";

        AssertContainsIgnoringWhitespace(
            "Describe(b: reader.Next(), a: reader.Next())",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Named_Arguments_To_A_Call_That_Binds_To_Nothing()
    {
        // Without the method csf cannot see the conversions the arguments go through, and
        // a user-defined conversion runs code.
        var source
            = "class C { void F() { G(z: 1, a: 2); } }";

        AssertContainsIgnoringWhitespace(
            "G(z: 1, a: 2)",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_Nested_Initializers()
    {
        // A nested initializer runs the setters of the member it reaches, in the order written.
        var source
            = "public sealed class Cell { public int Value { set { } } }"
                + " public sealed class Panel { public Cell First { get; } = "
                + "new(); public Cell Second { get; } = new(); "
                + "} class C { Panel F() => new Panel { Second "
                + "= { Value = 2 }, First = { Value = 1 } }; }";

        AssertContainsIgnoringWhitespace(
            "new Panel { Second = { Value = 2 }, First = { Value = 1 } }",
            source);
    }

    [Fact]
    public void Keeps_The_Order_Of_With_Values_That_Run_Code()
    {
        var source
            = Reader
                + " public sealed record Window { public int End { get; init; } public int Start { get; init; } }"
                + " class C { Window F(Reader reader) => new Window() with { Start = reader.Next(), End = reader.Next() }; }";

        AssertContainsIgnoringWhitespace(
            "with { Start = reader.Next(), End = reader.Next() }",
            source);
    }

    [Fact]
    public void Leaves_Initializer_Straddling_A_Conditional_Directive_Alone()
    {
        // An initializer entry inside a #if block must not be hoisted out of its
        // guard by the alphabetical sort, or it compiles unconditionally and breaks
        // under the configuration that excludes it (Spectre.Console
        // TypeConverterHelper's `#if !NETSTANDARD2_0` map entries, CS0246).
        const string source
            = """
            class Foo { public int A { get; set; } public int B { get; set; } public int C { get; set; } }
            class C
            {
                Foo M()
                    => new Foo
                    {
                        C = 3,
            #if BAR
                        A = 1,
            #endif
                        B = 2,
                    };
            }
            """;

        var result
            = Rewrite(
                source);

        // The sort is skipped, so the #if guard survives and the entries keep their
        // source order (C before B) rather than alphabetising to A, B, C.
        Assert
            .Contains(
                "#if BAR",
                result);

        Assert
            .True(
                result
                    .IndexOf(
                        "C =",
                        System
                            .StringComparison
                            .Ordinal)
                    < result
                        .IndexOf(
                            "B =",
                            System
                                .StringComparison
                                .Ordinal),
                result);
    }

    [Fact]
    public void Sorts_A_One_Line_Call_With_A_Comment_After_It()
    {
        // On a call that takes one line the comment speaks of the whole line, which keeps it.
        const string source
            = """
            class C
            {
                static int Area(int width, int height) => width * height;

                int F() => Area(width: 3, height: 5); // the area of the box
            }
            """;

        AssertContainsIgnoringWhitespace(
            "Area(height: 5, width: 3); // the area of the box",
            source);
    }

    [Fact]
    public void Sorts_All_Named_Args()
    {
        var source
            = """class C { void F() { G(z: 1, a: 2, m: 3); } void G(int a, int m, int z) { } }""";

        var output
            = Rewrite(
                source);

        Assert
            .Matches(
                @"G\(a:\s*2,\s*m:\s*3,\s*z:\s*1\)",
                output);
    }

    [Fact]
    public void Sorts_Attribute_Named_Args()
    {
        var source
            = "class AAttribute : System.Attribute { public int A { get; set; } public int Z; } [A(Z = 1, A = 2)] class C { }";

        AssertContainsIgnoringWhitespace(
            "[A(A = 2, Z = 1)]",
            source);
    }

    [Fact]
    public void Sorts_Fields_And_Auto_Properties_Assigned_From_Locals()
    {
        var source
            = "public sealed class Point { public int Y; public int X { get; "
                + "set; } } class C { Point F(int x, int "
                + "y) => new Point { Y = y, X = x }; }";

        AssertContainsIgnoringWhitespace(
            "new Point { X = x, Y = y }",
            source);
    }

    [Fact]
    public void Sorts_Named_Arguments_When_All_But_One_Are_Constants()
    {
        // A constant runs no code and reads no state, so it runs in any order.
        var source
            = Reader
                + """ class C { static string Describe(int a, int b) => ""; string F(Reader reader) => Describe(b: reader.Next(), a: 1); }""";

        AssertContainsIgnoringWhitespace(
            "Describe(a: 1, b: reader.Next())",
            source);
    }

    [Fact]
    public void Sorts_Named_Arguments_With_A_Comment_Inside_A_Value()
    {
        // A comment inside an argument moves with it.
        const string source
            = """
            class C
            {
                static int Apply(System.Func<int> z, int a) => z() + a;

                int F() => Apply(z: () => /* one */ 1, a: 2);
            }
            """;

        AssertContainsIgnoringWhitespace(
            "Apply(a: 2, z: () => /* one */ 1)",
            source);
    }

    [Fact]
    public void Sorts_Named_Constructor_Arguments_Of_An_Attribute_That_Binds_To_Nothing()
    {
        // An attribute's arguments are constants, and no user-defined conversion applies to
        // an attribute parameter's type.
        var source
            = "[Tag(weight: 2, name: \"x\")] class C { }";

        AssertContainsIgnoringWhitespace(
            "[Tag(name: \"x\", weight: 2)]",
            source);
    }

    [Fact]
    public void Sorts_Object_Initializer_Members()
    {
        var source
            = """class O { public int A { get; set; } public int Z { get; init; } } class C { void F() { var o = new O { Z = 1, A = 2 }; } }""";

        AssertContainsIgnoringWhitespace(
            "new O { A = 2, Z = 1 }",
            source);
    }

    [Fact]
    public void Sorts_The_Named_Tail_Of_A_Mixed_Call()
    {
        // A mixed call: the positional argument keeps its slot, and the named
        // arguments are alphabetised among the remaining slots. Pinning each
        // positional argument's slot index keeps binding by position intact.
        var source
            = """class C { void F() { G(1, z: 2, a: 3); } void G(int x, int a, int z) { } }""";

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                "G(1, a: 3, z: 2)",
                output);
    }

    [Fact]
    public void Sorts_The_Positional_Properties_Of_A_Record_In_A_With()
    {
        var source
            = "public sealed record Size(int Width, int Height);"
                + " class C { Size F(Size size) => size "
                + "with { Width = 3, Height = 5 }; }";

        AssertContainsIgnoringWhitespace(
            "size with { Height = 5, Width = 3 }",
            source);
    }

    // The sort moves each item with its own trivia, and the layout lays the whitespace out
    // afresh, so the order is compared without it.
    private static void AssertContainsIgnoringWhitespace(
        string expected,
        string source)
        => Assert
            .Contains(
                WithoutWhitespace(
                    expected),
                WithoutWhitespace(
                    Rewrite(
                        source)));

    private static string WithoutWhitespace(
        string text)
        => System
            .Text
            .RegularExpressions
            .Regex
            .Replace(
                text,
                @"\s+",
                "");

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        return new AlphabetizeCallSiteRewriter(
            SemanticModelProvider
                .ForSingleTree(
                    syntaxTree))
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
