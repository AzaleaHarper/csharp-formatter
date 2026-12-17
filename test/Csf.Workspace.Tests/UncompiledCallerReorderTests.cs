using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A call the reorder cannot rewrite must keep its method's parameters where they are.
/// Before 2026-12-14 the declaration was reordered and the call kept its old argument order
/// when the call sat in a file with a syntax error, or in a file that mixes line endings (csf
/// leaves such a file unchanged): with the error fixed, or as written, <c>Sub(10, 3)</c> then
/// computed 3 − 10. A call in an inactive <c>#if</c> branch is rewritten: through a target
/// framework that compiles the branch, or through a variant compilation with the branch's
/// symbols defined when none does (#308).
/// </summary>
public sealed class UncompiledCallerReorderTests
{
    private const string Calc
        = """
        static class Calc
        {
            public static int Sub(int minuend, int amount) => minuend - amount;
        }
        """;

    [Fact]
    public void A_Call_In_A_File_With_A_Syntax_Error_Keeps_The_Order()
    {
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                    int Broken() { return 1 }
                }
                """);

        Assert
            .Contains(
                "Sub(int minuend, int amount)",
                output[0]);
    }

    [Fact]
    public void A_Call_Whose_Own_Syntax_Is_Broken_Keeps_The_Order()
    {
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3;
                }
                """);

        Assert
            .Contains(
                "Sub(int minuend, int amount)",
                output[0]);
    }

    [Fact]
    public void A_Call_In_An_Inactive_Branch_Is_Rewritten()
    {
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                #if FOO
                    int Run() => Calc.Sub(10, 3);
                #else
                    int Run() => 7;
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                output[1]);
    }

    [Fact]
    public void A_Call_In_A_File_That_Mixes_Line_Endings_Keeps_The_Order()
    {
        var output
            = Reordered(
                Calc,
                "class Use\r\n{\r\n    int Run() => Calc.Sub(10, 3);\n}\n");

        Assert
            .Contains(
                "Sub(int minuend, int amount)",
                output[0]);
    }

    [Fact]
    public void A_Target_Typed_New_In_An_Inactive_Branch_Is_Rewritten()
    {
        var output
            = Reordered(
                """
                class Box
                {
                    public Box(int width, int depth) { }
                }
                """,
                """
                class Use
                {
                    Box Make() => new Box(1, 2);
                #if FOO
                    Box Other() => new(3, 4);
                #endif
                }
                """);

        Assert
            .Contains(
                "Box(int depth, int width)",
                output[0]);

        Assert
            .Contains(
                "new(4, 3)",
                output[1]);
    }

    [Fact]
    public void An_Element_Access_In_An_Inactive_Branch_Is_Rewritten()
    {
        var output
            = Reordered(
                """
                class Grid
                {
                    public int this[int y, int x] => y * 10 + x;
                    int Read() => this[1, 2];
                #if FOO
                    int Other() => this[3, 4];
                #endif
                }
                """,
                "class Use { }");

        Assert
            .Contains(
                "this[int x, int y]",
                output[0]);

        Assert
            .Contains(
                "this[4, 3]",
                output[0]);
    }

    [Fact]
    public void An_Indexer_Read_Only_From_Compiled_Code_Is_Reordered()
    {
        // Control for the element-access case.
        var output
            = Reordered(
                """
                class Grid
                {
                    public int this[int y, int x] => y * 10 + x;
                    int Read() => this[1, 2];
                }
                """,
                "class Use { }");

        Assert
            .Contains(
                "this[int x, int y]",
                output[0]);

        Assert
            .Contains(
                "this[2, 1]",
                output[0]);
    }

    [Fact]
    public void A_Collection_Initializer_In_An_Inactive_Branch_Keeps_An_Add_Order()
    {
        var output
            = Reordered(
                """
                class Bag : System.Collections.IEnumerable
                {
                    public void Add(int second, int first) { }
                    public System.Collections.IEnumerator GetEnumerator() => null;
                }
                """,
                """
                class Use
                {
                    void Fill(Bag bag) => bag.Add(1, 2);
                #if FOO
                    Bag Other() => new Bag { { 3, 4 } };
                #endif
                }
                """);

        Assert
            .Contains(
                "Add(int second, int first)",
                output[0]);
    }

    [Fact]
    public void A_Name_In_An_Inactive_Branch_That_Names_No_Candidate_Keeps_The_Reorder()
    {
        // Control for the inactive-branch cases: only a name that could reach the method
        // blocks it.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    int Other() => Add(10, 3);
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                output[1]);
    }

    [Fact]
    public void The_Same_Caller_Without_The_Error_Is_Rewritten()
    {
        // Control for the syntax-error cases.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                    int Fine() { return 1; }
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                output[1]);
    }

    [Fact]
    public void A_Call_In_A_Branch_One_Target_Compiles_Is_Rewritten_Through_That_Target()
    {
        const string use
            = """
            class Use
            {
            #if NET9
                int Run() => Calc.Sub(10, 3);
            #else
                int Run() => 7;
            #endif
            }
            """;

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TwoTargetModel(
                        use));

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                rewrites[CalcPath]);

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                rewrites[UsePath]);
    }

    [Fact]
    public void A_Call_In_A_Branch_No_Target_Compiles_Is_Rewritten()
    {
        const string use
            = """
            class Use
            {
            #if NEVER
                int Run() => Calc.Sub(10, 3);
            #else
                int Run() => 7;
            #endif
                int Again() => Calc.Sub(10, 3);
            }
            """;

        var rewrites
            = WholeSetParameterReorder
                .Run(
                    TwoTargetModel(
                        use));

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                rewrites[CalcPath]);

        Assert
            .Equal(
                2,
                rewrites[UsePath].Split("Calc.Sub(3, 10)").Length - 1);
    }

    [Fact]
    public void An_Attribute_In_An_Inactive_Branch_Is_Rewritten()
    {
        // An attribute names its class without the Attribute suffix: [Size(3, 4)]
        // constructs SizeAttribute.
        var output
            = Reordered(
                """
                class SizeAttribute : System.Attribute
                {
                    public SizeAttribute(int width, int depth) { }
                }
                """,
                """
                [Size(1, 2)]
                class Use
                {
                #if FOO
                    [Size(3, 4)]
                    void Other() { }
                #endif
                }
                """);

        Assert
            .Contains(
                "SizeAttribute(int depth, int width)",
                output[0]);

        Assert
            .Contains(
                "[Size(4, 3)]",
                output[1]);
    }

    [Fact]
    public void An_Attribute_Used_Only_In_Compiled_Code_Is_Reordered()
    {
        // Control for the attribute case: the same attribute with no inactive use.
        var output
            = Reordered(
                """
                class SizeAttribute : System.Attribute
                {
                    public SizeAttribute(int width, int depth) { }
                }
                """,
                """
                [Size(1, 2)]
                class Use
                {
                }
                """);

        Assert
            .Contains(
                "SizeAttribute(int depth, int width)",
                output[0]);

        Assert
            .Contains(
                "[Size(2, 1)]",
                output[1]);
    }

    [Fact]
    public void A_Construction_Through_An_Alias_In_An_Inactive_Branch_Is_Rewritten()
    {
        // The alias is compiled, and the variant binds the branch through it.
        var output
            = Reordered(
                """
                global using B = Box;

                class Box
                {
                    public Box(int width, int depth) { }
                }
                """,
                """
                class Use
                {
                    Box Make() => new Box(1, 2);
                #if FOO
                    B Other() => new B(3, 4);
                #endif
                }
                """);

        Assert
            .Contains(
                "Box(int depth, int width)",
                output[0]);

        Assert
            .Contains(
                "new B(4, 3)",
                output[1]);
    }

    [Fact]
    public void An_Alias_In_An_Inactive_Branch_Reaches_Only_The_Type_It_Names()
    {
        // Control for the alias case: the alias stands for the type, not for the names that
        // qualify it, so a method that spells one of them is still reordered.
        var output
            = Reordered(
                """
                global using B = Sub.Tools.Box;

                static class Calc
                {
                    public static int Sub(int minuend, int amount) => minuend - amount;
                }

                namespace Sub.Tools
                {
                    class Box { }
                }
                """,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    B Other() => new B();
                    B Again(B box) => box;
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);
    }

    [Fact]
    public void A_Method_Group_In_An_Inactive_Branch_Keeps_The_Order()
    {
        // Control for the two cases below: a name with no argument list after it still
        // blocks.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    System.Func<int, int, int> Other() => Calc.Sub;
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int minuend, int amount)",
                output[0]);
    }

    [Fact]
    public void A_Qualifier_That_Spells_The_Name_In_An_Inactive_Branch_Keeps_The_Reorder()
    {
        // A name a dot follows is a namespace, a type or a value: a method group has no
        // members.
        var output
            = Reordered(
                Calc,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    int Other() => Sub.Tools.Run(10, 3);
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount, int minuend)",
                output[0]);
    }

    [Fact]
    public void A_Call_Without_Arguments_In_An_Inactive_Branch_Keeps_The_Reorder()
    {
        // A call that passes nothing binds alike whatever the order of the parameters.
        var output
            = Reordered(
                """
                public static class Calc
                {
                    public static int Sub(int minuend = 10, int amount = 3) => minuend - amount;
                }
                """,
                """
                class Use
                {
                    int Run() => Calc.Sub(10, 3);
                #if FOO
                    int Other() => Calc.Sub();
                #endif
                }
                """);

        Assert
            .Contains(
                "Sub(int amount = 3, int minuend = 10)",
                output[0]);
    }

    private static readonly string Root
        = Path
            .Combine(
                Path.GetTempPath(),
                "csf-uncompiled-caller");

    private static readonly string CalcPath
        = Path
            .Combine(
                Root,
                "Calc.cs");

    private static readonly string UsePath
        = Path
            .Combine(
                Root,
                "Use.cs");

    private static string[] Reordered(
        string first,
        string second)
        => WholeSetParameterReorder
            .Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "first.cs",
                        first),
                    new WholeSetParameterReorder.FileText(
                        "second.cs",
                        second),
                ])
            .Select(
                file => file
                    .Source)
            .ToArray();

    // One project with two target frameworks: net9.0 defines NET9, netstandard2.0 does not.
    private static WorkspaceModel TwoTargetModel(
        string use)
        => new(
            Compilations: [
                Compilation(
                    "net9.0",
                    use,
                    "NET9"),
                Compilation(
                    "netstandard2.0",
                    use),
            ],
            FormattingScope: [
                CalcPath,
                UsePath
            ],
            Universe: [
                CalcPath,
                UsePath
            ]);

    private static ProjectCompilation Compilation(
        string moniker,
        string use,
        params string[] symbols)
    {
        var parseOptions
            = CSharpParseOptions
                .Default
                .WithPreprocessorSymbols(
                    symbols);

        return new ProjectCompilation(
            FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                Calc,
                                parseOptions,
                                CalcPath),
                        CSharpSyntaxTree
                            .ParseText(
                                use,
                                parseOptions,
                                UsePath),
                    ]),
            new ProjectFile(
                CompileFiles: [
                    CalcPath,
                    UsePath
                ],
                ConditionalDefineConstants: [],
                DefineConstants: symbols,
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Disable,
                ProjectFilePath: Path
                    .Combine(
                        Root,
                        "P.csproj"),
                ProjectReferences: [],
                TargetFrameworks: [
                    new TargetFramework(
                        "net9.0"),
                    new TargetFramework(
                        "netstandard2.0")
                ]),
            new TargetFramework(
                moniker));
    }
}
