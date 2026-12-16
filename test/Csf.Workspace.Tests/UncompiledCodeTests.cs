using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="UncompiledCode"/> finds the source text no compilation of the file set
/// compiles (the <c>#if</c> branches every parse leaves off, the files no parse reads
/// without an error) and reads the names in it, so a reorder is blocked rather than
/// half-applied.
/// </summary>
public sealed class UncompiledCodeTests
{
    private const string ThreeBranches
        = """
        class C
        {
            void M()
            {
        #if A
                One();
        #elif B
                Two();
        #else
                Three();
        #endif
            }
        }
        """;

    private const string TwoBranches
        = """
        class C
        {
            void M()
            {
        #if FLAG
                One();
        #else
                Two();
        #endif
            }
        }
        """;

    [Fact]
    public void AliasTargets_Names_The_Type_Each_Alias_Stands_For()
    {
        var aliasTargets
            = UncompiledCode
                .AliasTargets(
                    [
                        Parse(
                            """
                            using B = Box;
                            global using Q = Outer.Inner.Qualified<int>;
                            using G = global::Outer.Thing;
                            using T = (int Left, int Right);
                            using R = int[];
                            namespace N
                            {
                                using K = Outer.Inner.Keyed;
                            }
                            """)
                    ]);

        Assert
            .Equal(
                [
                    "B",
                    "G",
                    "K",
                    "Q"
                ],
                aliasTargets
                    .Keys
                    .Order(
                        StringComparer.Ordinal));

        Assert
            .Equal(
                [
                    "Box"
                ],
                aliasTargets["B"]
                    .Order(
                        StringComparer.Ordinal));

        Assert
            .Equal(
                [
                    "Qualified"
                ],
                aliasTargets["Q"]
                    .Order(
                        StringComparer.Ordinal));

        Assert
            .Equal(
                [
                    "Thing"
                ],
                aliasTargets["G"]
                    .Order(
                        StringComparer.Ordinal));

        Assert
            .Equal(
                [
                    "Keyed"
                ],
                aliasTargets["K"]
                    .Order(
                        StringComparer.Ordinal));
    }

    [Fact]
    public void AliasTargets_Unites_The_Targets_Of_One_Alias_Across_Trees()
    {
        var aliasTargets
            = UncompiledCode
                .AliasTargets(
                    [
                        Parse(
                            "using B = Box;"),
                        Parse(
                            "using B = Crate;")
                    ]);

        Assert
            .Equal(
                [
                    "Box",
                    "Crate"
                ],
                aliasTargets["B"]
                    .Order(
                        StringComparer.Ordinal));
    }

    [Fact]
    public void In_Follows_An_Alias_A_Compiled_Tree_Declares()
    {
        var library
            = ParseFile(
                "/repo/Lib.cs",
                "global using B = Box; public class Box { public Box(int a, int b) { } } public class Crate { public Crate(int a, int b) { } }");

        var compilation
            = FileSetCompilation
                .Create(
                    [
                        library
                    ]);

        var references
            = UncompiledCode
                .In(
                    [
                        ParseFile(
                            "/repo/Broken.cs",
                            "class X { void M() { new B(1, 2); }"),
                        library
                    ]);

        Assert
            .True(
                references
                    .CouldReach(
                        Member(
                            compilation,
                            ".ctor",
                            "Box")));

        Assert
            .False(
                references
                    .CouldReach(
                        Member(
                            compilation,
                            ".ctor",
                            "Crate")));
    }

    [Fact]
    public void In_Leaves_A_File_Another_Parse_Compiles()
    {
        // The file breaks under one parse and compiles under another: its calls are bound
        // there, so its names block nothing.
        var library
            = ParseFile(
                "/repo/Lib.cs",
                "public static class Lib { public static void Make(int a, int b) { } }");

        var compilation
            = FileSetCompilation
                .Create(
                    [
                        library
                    ]);

        var references
            = UncompiledCode
                .In(
                    [
                        ParseFile(
                            "/repo/Caller.cs",
                            "class X { void M() { Lib.Make(1, 2); }"),
                        ParseFile(
                            "/repo/Caller.cs",
                            "class X { void M() { Lib.Make(1, 2); } }"),
                        library
                    ]);

        Assert
            .False(
                references
                    .CouldReach(
                        Member(
                            compilation,
                            "Make",
                            "Lib")));
    }

    [Fact]
    public void In_Reads_The_Names_Of_A_File_No_Parse_Compiles()
    {
        var library
            = ParseFile(
                "/repo/Lib.cs",
                "public static class Lib { public static void Make(int a, int b) { } public static void Other(int a, int b) { } }");

        var compilation
            = FileSetCompilation
                .Create(
                    [
                        library
                    ]);

        var references
            = UncompiledCode
                .In(
                    [
                        ParseFile(
                            "/repo/Broken.cs",
                            "class X { void M() { Lib.Make(1, 2); }"),
                        library
                    ]);

        Assert
            .True(
                references
                    .CouldReach(
                        Member(
                            compilation,
                            "Make",
                            "Lib")));

        Assert
            .False(
                references
                    .CouldReach(
                        Member(
                            compilation,
                            "Other",
                            "Lib")));
    }

    private static SyntaxTree ParseFile(
        string path,
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source,
                path: path);

    private static ISymbol Member(
        CSharpCompilation compilation,
        string memberName,
        string typeName)
        => compilation
            .GetTypeByMetadataName(
                typeName)!
            .GetMembers(
                memberName)
            .Single();

    [Fact]
    public void InactiveEverywhere_Gives_The_Branches_No_Parse_Takes()
    {
        var withA
            = Parse(
                ThreeBranches,
                "A");

        Assert
            .Equal(
                [
                    "Three();"
                ],
                Texts(
                    withA,
                    UncompiledCode
                        .InactiveEverywhere(
                            [
                                withA,
                                Parse(
                                    ThreeBranches,
                                    "B")
                            ])));
    }

    [Fact]
    public void InactiveEverywhere_Is_Empty_When_Every_Branch_Compiles_Somewhere()
        => Assert
            .Empty(
                UncompiledCode
                    .InactiveEverywhere(
                        [
                            Parse(
                                TwoBranches),
                            Parse(
                                TwoBranches,
                                "FLAG")
                        ]));

    [Fact]
    public void InactiveEverywhere_Is_Empty_When_No_Parse_Is_Without_An_Error()
        => Assert
            .Empty(
                UncompiledCode
                    .InactiveEverywhere(
                        [
                            Parse(
                                TwoBranches + "\n}")
                        ]));

    [Fact]
    public void InactiveEverywhere_Reads_Only_The_Parses_Without_An_Error()
    {
        // The broken parse leaves `One();` off, which would empty the intersection if it
        // counted; it does not parse the file, so only the clean parse says what is inactive.
        var clean
            = Parse(
                TwoBranches,
                "FLAG");

        Assert
            .Equal(
                [
                    "Two();"
                ],
                Texts(
                    clean,
                    UncompiledCode
                        .InactiveEverywhere(
                            [
                                Parse(
                                    TwoBranches + "\n}"),
                                clean
                            ])));
    }

    [Fact]
    public void InactiveSpans_Follows_The_Symbols_The_Parse_Defines()
    {
        var syntaxTree
            = Parse(
                TwoBranches,
                "FLAG");

        Assert
            .Equal(
                [
                    "Two();"
                ],
                Texts(
                    syntaxTree,
                    UncompiledCode
                        .InactiveSpans(
                            syntaxTree)));
    }

    [Fact]
    public void InactiveSpans_Gives_The_Branch_The_Parse_Leaves_Off()
    {
        var syntaxTree
            = Parse(
                TwoBranches);

        Assert
            .Equal(
                [
                    "One();"
                ],
                Texts(
                    syntaxTree,
                    UncompiledCode
                        .InactiveSpans(
                            syntaxTree)));
    }

    private static List<string> Texts(
        SyntaxTree syntaxTree,
        IReadOnlyList<TextSpan> spans)
        => spans
            .Select(
                span =>
                    syntaxTree
                        .GetText()
                        .ToString(
                            span)
                        .Trim())
            .ToList();

    [Fact]
    public void InactiveSpans_Is_Empty_Without_Directives()
        => Assert
            .Empty(
                UncompiledCode
                    .InactiveSpans(
                        Parse(
                            "class C { void M() { One(); } }")));

    private static SyntaxTree Parse(
        string source,
        params string[] symbols)
        => CSharpSyntaxTree
            .ParseText(
                source,
                CSharpParseOptions
                    .Default
                    .WithPreprocessorSymbols(
                        symbols));
}
