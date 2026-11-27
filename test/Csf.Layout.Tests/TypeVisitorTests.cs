using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.TypeVisitor"/> behaviors introduced in Plan 2 /
/// Task 10: nested type declarations, positional record parameter lists, and
/// bodyless records. Header / brace / member-blank-line behavior introduced in
/// earlier tasks is covered by <see cref="TypeVisitorBlankLineTests"/> and the
/// per-member-kind visitor test classes.
/// </summary>
public class TypeVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Bodyless_Record_With_No_Parameters_Renders_Header_With_Semicolon()
    {
        var source
            = "public record Foo;";

        Assert
            .Equal(
                "public record Foo;\n",
                Render(
                    source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Fact]
    public void Bodyless_Record_With_Parameters_Chops_Param_List_Then_Semicolon()
    {
        var source
            = "public record Point(int X, int Y);";

        Assert
            .Equal(
                "public record Point(\n    int X,\n    int Y);\n",
                Render(
                    source));
    }

    [Fact]
    public void Empty_Nested_Class_Renders_Inline_Inside_Outer_Body()
    {
        var source
            = "public class Outer { public class Inner { } }";

        Assert
            .Equal(
                "public class Outer\n{\n    public class Inner { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Extension_Block_Hugs_Its_Receiver_Parameter_List()
    {
        var source
            = """public static class E { extension (string text) { public int Size() { return 0; } } }""";

        Assert
            .Equal(
                "public static class E\n{\n    extension(\n        string text)\n    {\n        public int Size()\n        {\n            return 0;\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Extension_Block_Hugs_Type_Parameters_And_Chops_Constraints()
    {
        var source
            = "public static class E { extension <T> (IEnumerable<T>) where T : notnull { } }";

        Assert
            .Equal(
                "public static class E\n{\n    extension<T>(\n        IEnumerable<T>)\n        where T : notnull { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_Class_With_Field_Indents_Two_Levels()
    {
        var source
            = """public class Outer { public class Inner { private int _x; } }""";

        Assert
            .Equal(
                "public class Outer\n{\n    public class Inner\n    {\n        private int _x;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_Class_With_Members_Triggers_Blank_Line_After()
    {
        // A nested type with members "has content" per spec § 4.8 — blank line after.
        // Both members are nested types so canonical member order keeps a nested
        // type as the follower (a field would sort ahead of them).
        var source
            = """public class Outer { public class A { private int _x; } public class B { } }""";

        Assert
            .Equal(
                "public class Outer\n{\n    public class A\n    {\n        private int _x;\n    }\n\n    public class B { }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_Delegate_Inside_Class_Renders_With_Semicolon()
    {
        var source
            = "public class C { public delegate void Handler(int x); }";

        Assert
            .Equal(
                "public class C\n{\n    public delegate void Handler(\n        int x);\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Nested_Enum_Inside_Class_Renders_With_Members()
    {
        var source
            = "public class C { public enum Color { Red, Blue, } }";

        Assert
            .Equal(
                "public class C\n{\n    public enum Color\n    {\n        Red,\n        Blue,\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Record_With_Body_Renders_Positional_Params_And_Member_Block()
    {
        var source
            = "public record Point(int X) { public int Y { get; } }";

        Assert
            .Equal(
                "public record Point(\n    int X)\n{\n    public int Y { get; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Record_With_Class_Keyword_Preserves_Both_Tokens()
    {
        // `record class` and `record struct` are both valid; the class/struct keyword is
        // preserved alongside the record keyword.
        var source
            = "public record class Point(int X);";

        Assert
            .Equal(
                "public record class Point(\n    int X);\n",
                Render(
                    source));
    }

    [Fact]
    public void Record_With_Struct_Keyword_Preserves_Both_Tokens()
    {
        var source
            = "public record struct Point(int X);";

        Assert
            .Equal(
                "public record struct Point(\n    int X);\n",
                Render(
                    source));
    }

    [Fact]
    public void Two_Nested_Empty_Classes_Are_Separated_By_A_Blank_Line()
    {
        // Every pair of consecutive members breathes — two empty nested classes
        // are separated by exactly one blank line.
        var source
            = """public class Outer { public class A { } public class B { } }""";

        Assert
            .Equal(
                "public class Outer\n{\n    public class A { }\n\n    public class B { }\n}\n",
                Render(
                    source));
    }
}
