using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ConcatToInterpolationRewriterTests
{
    [Theory]
    [InlineData(
        "\\e",
        "\\u001b")]
    [InlineData(
        "\\u001b",
        "\\u001b")]
    [InlineData(
        "\\x1b",
        "\\u001b")]
    [InlineData(
        "\\a",
        "\\u0007")]
    [InlineData(
        "\\u0085",
        "\\u0085")]
    [InlineData(
        "\\u2028",
        "\\u2028")]
    public void A_Control_Character_Is_Written_As_An_Escape_Not_As_Itself(
        string escapeInSource,
        string escapeInOutput)
    {
        // The merged literal used to hold the decoded character raw: `"\e[0m" + x` became
        // `$"<U+001B>[0m{x}"`, a control byte in the source. Every control character and
        // the two line separators now come out as `\uXXXX`.
        var rewritten
            = Rewrite(
                $"class C {{ string F(string x) => \"{escapeInSource}[0m\" + x; }}");

        Assert
            .Contains(
                $"$\"{escapeInOutput}[0m{{x}}\"",
                rewritten);

        // Ordinal: a culture-aware search treats a control character as ignorable and
        // "finds" it at position 0 of any string.
        Assert
            .DoesNotContain(
                "\u001b",
                rewritten,
                StringComparison.Ordinal);
    }

    [Fact]
    public void A_Line_Of_Exactly_The_Limit_Is_Not_Past_It()
    {
        ConcatMergeLedger ledger
            = new();

        Rewrite(
            "class C { string F(string a) => \"x \" + a; }",
            ledger);

        var line
            = "$\"x {a}\";"
                .PadLeft(
                    80);

        Assert
            .False(
                ledger
                    .ExcludeMergesPastTheLimit(
                        $"{line}\n",
                        80));

        Rewrite(
            "class C { string F(string a) => \"x \" + a; }",
            ledger);

        Assert
            .True(
                ledger
                    .ExcludeMergesPastTheLimit(
                        $" {line}\n",
                        80));
    }

    [Fact]
    public void An_Exclusion_Holds_However_The_Operand_Was_Laid_Out()
    {
        // The pass that merged the chain flat found its line past the limit; the next pass
        // sees the concatenation laid out, its operand broken below the receiver, and must
        // not make the same merge.
        ConcatMergeLedger ledger
            = new();

        Rewrite(
            "class C { string Name; string F() => \"long \" + this.Name; }",
            ledger);

        Assert
            .True(
                ledger
                    .ExcludeMergesPastTheLimit(
                        $"    string F() => $\"long {{this.Name}}\";{new string(' ', 70)}\n",
                        80));

        var again
            = Rewrite(
                "class C { string Name; string F()\n        => \"long \"\n            + this\n                .Name; }",
                ledger);

        Assert
            .DoesNotContain(
                "$\"",
                again);
    }

    [Fact]
    public void Builds_A_Hole_On_One_Line_Whatever_Breaks_Its_Operand_Held()
    {
        // csf's own layout of a kept concatenation breaks a value's member below it; a
        // later pass that merges the chain writes the hole on one line.
        var output
            = Rewrite(
                "class C { string Name; string F() { return \"hi \" + this\n            .Name + \"!\"; } }");

        Assert
            .Contains(
                "$\"hi {this.Name}!\"",
                output);
    }

    [Fact]
    public void Drops_An_Empty_Literal_From_The_Interpolation()
    {
        // `s + ""` is `$"{s}"`: an empty text token in the rewritten tree is not in its
        // reparse, and the round-trip check refused the file.
        const string source
            = """
            class C
            {
                private const string Prefix = "p:";

                string N(string s) => s + "";

                string P() => "" + Prefix + "" + "x";
            }
            """;

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var rewritten
            = new ConcatToInterpolationRewriter(
                SemanticModelProvider
                    .ForSingleTree(
                        syntaxTree))
                .Visit(
                    syntaxTree
                        .GetRoot());

        Assert
            .Contains(
                "=> $\"{s}\";",
                rewritten
                    .ToFullString());

        Assert
            .Contains(
                "=> $\"{Prefix}x\";",
                rewritten
                    .ToFullString());

        Assert
            .DoesNotContain(
                rewritten
                    .DescendantTokens(),
                static token => token
                    .IsKind(
                        SyntaxKind.InterpolatedStringTextToken)
                    && token.Text.Length == 0);
    }

    [Fact]
    public void Drops_The_Parens_Around_A_Converted_Chain()
    {
        // #284: `("test@" + domain)` converted to `($"test@{domain}")` kept the
        // wrapper that was load-bearing for the concat — but an interpolated
        // string is a primary expression, so the parens are pure noise
        // (IDE0047) in every context and must go with the conversion.
        var output
            = Rewrite(
                """class C { string F(string domain) { return M(("test@" + domain)); } string M(string s) => s; }""");

        Assert
            .Contains(
                "M($\"test@{domain}\")",
                output);
    }

    [Fact]
    public void Escapes_Quotes_And_Backslashes_In_Literal_Text()
    {
        // A literal containing " or \ must be escaped inside the interpolation.
        var output
            = Rewrite(
                "class C { string F(string x) { return \"a\\\"c\\\\d\" + x; } }");

        Assert
            .Contains(
                "$\"a\\\"c\\\\d{x}\"",
                output);
    }

    [Theory]
    [InlineData(
        "string",
        "\"a\"; null; \"\"")]
    [InlineData(
        "char",
        "'c'; 'ß'")]
    [InlineData(
        "bool",
        "true; false")]
    [InlineData(
        "sbyte",
        "-5; sbyte.MinValue")]
    [InlineData(
        "byte",
        "200; default")]
    [InlineData(
        "short",
        "-300; short.MaxValue")]
    [InlineData(
        "ushort",
        "6; ushort.MaxValue")]
    [InlineData(
        "int",
        "-1234567; 0")]
    [InlineData(
        "uint",
        "4000000000; default")]
    [InlineData(
        "long",
        "-9000000000; long.MinValue")]
    [InlineData(
        "ulong",
        "18000000000000000000; default")]
    [InlineData(
        "nint",
        "-7; default")]
    [InlineData(
        "nuint",
        "7; default")]
    [InlineData(
        "float",
        "-1.5f; 1e20f; 1e-7f; float.NaN; float.PositiveInfinity; default")]
    [InlineData(
        "double",
        "-1234.5678; 0.1; 1e-7; double.NaN; double.NegativeInfinity; default")]
    [InlineData(
        "decimal",
        "-1234.50m; 0.001m; default")]
    [InlineData(
        "Access",
        "Access.Read | Access.Write; Access.None; (Access)8; default")]
    [InlineData(
        "Level",
        "Level.Low; (Level)42; default")]
    [InlineData(
        "DateTime",
        "new DateTime(2024, 3, 5, 14, 7, 9, 250); DateTime.MaxValue; default")]
    [InlineData(
        "DateTimeOffset",
        "new DateTimeOffset(2024, 3, 5, 14, 7, 9, TimeSpan.FromHours(-5)); default")]
    [InlineData(
        "TimeSpan",
        "TimeSpan.FromSeconds(-90.5); TimeSpan.FromDays(3.25); default")]
    [InlineData(
        "Guid",
        "new Guid(\"0f8fad5b-d9cb-469f-a165-70867728950e\"); default")]
    [InlineData(
        "DateOnly",
        "new DateOnly(2024, 3, 5); default")]
    [InlineData(
        "TimeOnly",
        "new TimeOnly(14, 7, 9, 250); default")]
    [InlineData(
        "int?",
        "-5; null")]
    [InlineData(
        "double?",
        "-1.5; null")]
    [InlineData(
        "Access?",
        "Access.Write; null")]
    [InlineData(
        "DateTime?",
        "new DateTime(2024, 3, 5); null")]
    [InlineData(
        "Point",
        "new Point { X = -3 }; default")]
    [InlineData(
        "Point?",
        "new Point { X = 1 }; null")]
    [InlineData(
        "Tag",
        "new Tag(); null")]
    public void Folds_A_Value_That_Formats_The_Same_In_A_Hole(
        string type,
        string values)
    {
        // `+` formats a value with ToString(); a hole with ISpanFormattable.TryFormat or
        // IFormattable.ToString(null, null) when the value has them. For these types the two
        // agree, in a culture other than the invariant one too.
        var names
            = values
                .Split(
                    ';')
                .Select(
                    (_, index) => $"v{index}")
                .ToArray();

        var declarations
            = string
                .Join(
                    ", ",
                    values
                        .Split(
                            ';')
                        .Select(
                            (
                                value,
                                index) => $"{names[index]} = {value.Trim()}"));

        var chain
            = string
                .Join(
                    " + \"|\" + ",
                    names);

        var source
            = InGermanCulture(
                $"{type} {declarations}; return \"x\" + {chain};");

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                Executed
                    .Run(
                        source),
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                "return $\"x{v0}",
                rewritten);
    }

    [Fact]
    public void Formats_In_The_Culture_The_Probe_Sets()
    {
        // The probe's culture is in force: a decimal comma before the rewrite and after it.
        var source
            = InGermanCulture(
                """double fraction = -1234.5; DateTime moment = new DateTime(2024, 3, 5, 14, 7, 9); return "x" + fraction + "|" + moment;""");

        Assert
            .Equal(
                "x-1234,5|05.03.2024 14:07:09",
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                "x-1234,5|05.03.2024 14:07:09",
                Executed
                    .Run(
                        Rewrite(
                            source)));
    }

    // A probe whose body runs in the de-DE culture, put back afterwards, with a flags enum,
    // a plain enum, a struct and a sealed class that format through ToString() alone.
    private static string InGermanCulture(
        string body)
        => $$"""
            using System;
            using System.Globalization;
            [Flags] enum Access { None = 0, Read = 1, Write = 2 }
            enum Level { Low = -1, High = 5 }
            struct Point
            {
                public int X;
                public override string ToString() => X < 0 ? "negative point" : "point";
            }
            sealed class Tag
            {
                public override string ToString() => "tag";
            }
            static class Probe
            {
                public static string Run()
                {
                    var culture = CultureInfo.CurrentCulture;
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                    try
                    {
                        {{body}}
                    }
                    finally
                    {
                        CultureInfo.CurrentCulture = culture;
                    }
                }
            }
            """;

    [Fact]
    public void Keeps_A_Chain_Whose_Merge_Came_Out_Past_The_Limit()
    {
        // FormatRunner hands the ledger the rendered pass: a merge whose line is past the
        // limit is excluded, and the same pass formatted again keeps that concatenation and
        // merges the rest.
        const string source
            = """class C { string F(string a, string b) { var x = "long " + a; var y = "short " + b; return x + y; } }""";

        ConcatMergeLedger ledger
            = new();

        var merged
            = Rewrite(
                source,
                ledger);

        Assert
            .Contains(
                "$\"long {a}\"",
                merged);

        var rendered
            = $"        var x = $\"long {{a}}\";{new string(' ', 60)}\n        var y = $\"short {{b}}\";\n";

        Assert
            .True(
                ledger
                    .ExcludeMergesPastTheLimit(
                        rendered,
                        80));

        Assert
            .True(
                ledger
                    .IsExcluded(
                        "$\"long {a}\""));

        Assert
            .False(
                ledger
                    .IsExcluded(
                        "$\"short {b}\""));

        var again
            = Rewrite(
                source,
                ledger);

        Assert
            .Contains(
                "\"long \" + a",
                again);

        Assert
            .Contains(
                "$\"short {b}\"",
                again);

        // Nothing more past the limit: the pass is done.
        Assert
            .False(
                ledger
                    .ExcludeMergesPastTheLimit(
                        "        var y = $\"short {b}\";\n",
                        80));
    }

    [Fact]
    public void Keeps_A_Chain_Whose_Operand_Holds_A_Comment()
    {
        var output
            = Rewrite(
                "class C { string Name; string F() { return \"hi \" + this // note\n            .Name; } }");

        Assert
            .Contains(
                "\"hi \" + this // note",
                output);
    }

    [Theory]
    [InlineData(
        "var money = new Money(); return \"x\" + money;",
        "\"x\" + money")]
    [InlineData(
        "var celsius = new Celsius(); return \"x\" + celsius;",
        "\"x\" + celsius")]
    [InlineData(
        "Celsius? maybe = new Celsius(); return \"x\" + maybe;",
        "\"x\" + maybe")]
    [InlineData(
        "Animal animal = new Dog(); return \"x\" + animal;",
        "\"x\" + animal")]
    [InlineData(
        "object boxed = new Money(); return \"x\" + boxed;",
        "\"x\" + boxed")]
    [InlineData(
        "return Show(new Money());",
        "\"x\" + value")]
    public void Keeps_A_Value_A_Hole_Would_Format_Differently(
        string body,
        string kept)
    {
        // Each value's ToString() says "plain"; IFormattable.ToString(format, provider) and
        // ISpanFormattable.TryFormat, which a hole calls, say otherwise. A class not sealed,
        // object and a type parameter may hold such a value at run time.
        var source
            = $$"""
            using System;
            sealed class Money : IFormattable
            {
                public override string ToString() => "plain";
                public string ToString(string? format, IFormatProvider? provider) => "formatted";
            }
            struct Celsius : ISpanFormattable
            {
                public override string ToString() => "plain";
                public string ToString(string? format, IFormatProvider? provider) => "formatted";
                public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
                {
                    charsWritten = 0;
                    if (!"spanned".AsSpan().TryCopyTo(destination))
                    {
                        return false;
                    }
                    charsWritten = 7;
                    return true;
                }
            }
            class Animal
            {
                public override string ToString() => "plain";
            }
            sealed class Dog : Animal, IFormattable
            {
                public string ToString(string? format, IFormatProvider? provider) => "formatted";
            }
            static class Probe
            {
                public static string Run() { {{body}} }
                static string Show<T>(T value) => "x" + value;
            }
            """;

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                "xplain",
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                "xplain",
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                kept,
                rewritten);
    }

    [Fact]
    public void Keeps_The_Parens_Around_A_Preexisting_Interpolated_String()
    {
        // Paren removal rides ON the conversion only — a `($"...")` already in
        // the source is not this rule's business.
        var output
            = Rewrite(
                """class C { string F(string domain) { return M(($"test@{domain}")); } string M(string s) => s; }""");

        Assert
            .Contains(
                "M(($\"test@{domain}\"))",
                output);
    }

    [Theory]
    [InlineData("\"Processed {Count} items for \" + count")]
    [InlineData("\"{\" + count + \"}\"")]
    [InlineData("count + \" }\"")]
    public void Leaves_A_Chain_Alone_When_A_Literal_Holds_A_Brace(
        string chain)
    {
        // `{` and `}` would double in the interpolated string (`{Count}` becomes
        // `{{Count}}`), which reads worse than the concatenation, a logging template above
        // all.
        var output
            = Rewrite(
                $"class C {{ string F(string count) {{ return {chain}; }} }}");

        Assert
            .Contains(
                $"return {chain};",
                output);
    }

    [Fact]
    public void Leaves_All_Literal_Concatenation_Alone()
    {
        // A concat of only string literals has no interpolation holes; converting it
        // to $"..." gains nothing and yields a CONSTANT interpolated string (a C# 10
        // feature) that fails to compile in a constant context (attribute / const)
        // under an older language version (CS8370). Regression for Stateless's
        // [assembly: InternalsVisibleTo("..." + "...")].
        var output
            = Rewrite(
                "class C { const string S = \"a\" + \"b\" + \"c\"; }");

        Assert
            .DoesNotContain(
                "$\"",
                output);

        Assert
            .Contains(
                "\"a\" + \"b\" + \"c\"",
                output);
    }

    [Fact]
    public void Leaves_Already_Interpolated_Operand_Alone()
    {
        // An operand that is itself an interpolated string is left untouched.
        var output
            = Rewrite(
                "class C { string F(string x) { return \"hi \" + $\"{x}\"; } }");

        Assert
            .DoesNotContain(
                "$\"hi ",
                output);
    }

    [Fact]
    public void Leaves_Char_Plus_Char_Alone()
    {
        // 'a' + 'b' is integer arithmetic, not string concatenation.
        var output
            = Rewrite(
                "class C { int F() { return 'a' + 'b'; } }");

        Assert
            .DoesNotContain(
                "$\"",
                output);
    }

    [Fact]
    public void Leaves_Integer_Addition_Alone()
    {
        Assert
            .Contains(
                "a + b",
                Rewrite(
                    "class C { int F(int a, int b) { return a + b; } }"));
    }

    [Fact]
    public void Leaves_Invocation_Operand_Alone()
    {
        // A method call could have a side effect; only simple names / member access
        // are rewritten, so this concatenation is kept.
        var output
            = Rewrite(
                """class C { string G() { return "y"; } string F() { return "hi " + G(); } }""");

        Assert
            .Contains(
                "\"hi \" + G()",
                output);

        Assert
            .DoesNotContain(
                "$\"",
                output);
    }

    [Fact]
    public void Leaves_Plus_Equals_Alone()
    {
        // Compound assignment is not a BinaryExpression and is never rewritten.
        var output
            = Rewrite(
                "class C { void F(string x) { x += \"!\"; } }");

        Assert
            .Contains(
                "x += \"!\"",
                output);
    }

    [Fact]
    public void Measures_Only_The_Merges_Made_Since_The_Last_Check()
    {
        ConcatMergeLedger ledger
            = new();

        Rewrite(
            "class C { string F(string a) => \"x \" + a; }",
            ledger);

        Assert
            .False(
                ledger
                    .ExcludeMergesPastTheLimit(
                        "    $\"x {a}\";\n",
                        80));

        // The merge was measured and fit: a later check with no merge since has nothing to
        // measure, however long the line now is.
        Assert
            .False(
                ledger
                    .ExcludeMergesPastTheLimit(
                        $"{new string(' ', 80)}$\"x {{a}}\";\n",
                        80));
    }

    [Fact]
    public void Rewrites_Char_Operand_When_Chain_Is_String_Typed()
    {
        // "x" + 'a' is string concatenation; the char becomes an interpolation hole.
        var output
            = Rewrite(
                "class C { string F() { return \"x\" + 'a'; } }");

        Assert
            .Contains(
                "$\"x{'a'}\"",
                output);
    }

    [Fact]
    public void Rewrites_Member_Access_Operand()
    {
        var output
            = Rewrite(
                """class C { string Name; string F() { return "hi " + this.Name; } }""");

        Assert
            .Contains(
                "$\"hi {this.Name}\"",
                output);
    }

    [Fact]
    public void Rewrites_String_Plus_Variable_To_Interpolation()
    {
        var output
            = Rewrite(
                "class C { string F(string name) { return \"hi \" + name; } }");

        Assert
            .Contains(
                "$\"hi {name}\"",
                output);
    }

    [Fact]
    public void Rewrites_Three_Operand_Chain()
    {
        var output
            = Rewrite(
                "class C { string F(string x) { return \"a\" + x + \"b\"; } }");

        Assert
            .Contains(
                "$\"a{x}b\"",
                output);
    }

    [Fact]
    public void The_Common_Escapes_Keep_Their_Short_Spelling()
    {
        var rewritten
            = Rewrite(
                "class C { string F(string x) => \"a\\tb\\nc\\\"d\\\\e\\0\" + x; }");

        Assert
            .Contains(
                "$\"a\\tb\\nc\\\"d\\\\e\\0{x}\"",
                rewritten);
    }

    private static string Rewrite(
        string source,
        ConcatMergeLedger? ledger = null)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new ConcatToInterpolationRewriter(
            semanticModel,
            ledger)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
