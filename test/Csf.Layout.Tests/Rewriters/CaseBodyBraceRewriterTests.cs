using System.Diagnostics.CodeAnalysis;
using System.Runtime.Loader;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class CaseBodyBraceRewriterTests
{
    private static System.Collections.Generic.IReadOnlyList<MetadataReference>
        PlatformReferences
    {
        get
        {
            var trustedPlatformAssemblies
                = (string)AppContext
                    .GetData(
                        "TRUSTED_PLATFORM_ASSEMBLIES")!;

            return trustedPlatformAssemblies
                .Split(
                    System
                        .IO
                        .Path
                        .PathSeparator)
                .Select(
                    path => (MetadataReference)MetadataReference
                        .CreateFromFile(
                            path))
                .ToList();
        }
    }

    public static TheoryData<string, bool, string> BindingClearedSources()
        => new()
        {

            {
                "class declared in the file",
                true,
                """
                    sealed class Box { }
                    class C
                    {
                        static object F(int k)
                        {
                            switch (k)
                            {
                                case 1:
                                    Box shared = new Box();
                                    return shared;
                                case 2:
                                    shared = new Box();
                                    return shared;
                                default:
                                    return null;
                            }
                        }
                    }
                    """
            },

            {
                "library class",
                true,
                """
                    class C
                    {
                        static object F(int k)
                        {
                            switch (k)
                            {
                                case 1:
                                    System.Text.StringBuilder shared = new System.Text.StringBuilder();
                                    return shared;
                                case 2:
                                    shared = new System.Text.StringBuilder();
                                    return shared;
                                default:
                                    return null;
                            }
                        }
                    }
                    """
            },

            {
                "library struct",
                true,
                """
                    class C
                    {
                        static object F(int k)
                        {
                            switch (k)
                            {
                                case 1:
                                    System.Guid shared = System.Guid.NewGuid();
                                    return shared;
                                case 2:
                                    shared = System.Guid.Empty;
                                    return shared;
                                default:
                                    return null;
                            }
                        }
                    }
                    """
            },
        };

    public static TheoryData<string, string> BindingKeepsSources()
        => new()
        {

            {
                "Span",
                """
                    class C
                    {
                        static int F(int k, int[] items)
                        {
                            switch (k)
                            {
                                case 1:
                                    System.Span<int> shared = items;
                                    return shared.Length;
                                case 2:
                                    shared = items;
                                    return shared.Length;
                                default:
                                    return 0;
                            }
                        }
                    }
                    """
            },

            {
                "ref struct declared in the file",
                """
                    ref struct Cursor
                    {
                        public int Position;
                    }

                    class C
                    {
                        static int F(int k)
                        {
                            switch (k)
                            {
                                case 1:
                                    Cursor shared = new Cursor();
                                    return shared.Position;
                                case 2:
                                    shared = default;
                                    return shared.Position;
                                default:
                                    return 0;
                            }
                        }
                    }
                    """
            },

            {
                "type parameter",
                """
                    class C
                    {
                        static T F<T>(int k, T value)
                        {
                            switch (k)
                            {
                                case 1:
                                    T shared = value;
                                    return shared;
                                case 2:
                                    shared = value;
                                    return shared;
                                default:
                                    return value;
                            }
                        }
                    }
                    """
            },

            {
                "unresolved type",
                """
                    class C
                    {
                        static object F(int k)
                        {
                            switch (k)
                            {
                                case 1:
                                    Missing.Widget shared = null;
                                    return shared;
                                case 2:
                                    shared = null;
                                    return shared;
                                default:
                                    return null;
                            }
                        }
                    }
                    """
            },
        };

    /// <summary>
    /// A named type splits only when binding clears it: a class or struct the model
    /// resolves is marked and hoisted, so its switch is braced.
    /// </summary>
    [Theory]
    [MemberData(nameof(BindingClearedSources))]
    public void Hoists_A_Named_Type_That_Binding_Clears(
        string shape,
        bool clearedByBinding,
        string source)
    {
        Assert
            .True(
                clearedByBinding,
                shape);

        var rewritten
            = RewriteWithModel(
                source);

        var methodBody
            = rewritten
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single()
                .Body!;

        Assert
            .IsType<LocalDeclarationStatementSyntax>(
                methodBody
                    .Statements[0]);

        Assert
            .All(
                methodBody
                    .Statements
                    .OfType<SwitchStatementSyntax>()
                    .Single()
                    .Sections,
                section => Assert
                    .IsType<BlockSyntax>(
                        Assert
                            .Single(
                                section
                                    .Statements)));

        AssertCompiles(
            rewritten);
    }

    [Fact]
    public void Hoists_Explicitly_Typed_Cross_Section_Local_And_Wraps_Sections()
    {
        // `msg` is declared in `case 1:` and referenced in `case 2:` —
        // cross-section scope. It is an explicitly-typed single-variable local,
        // so it is HOISTABLE: the rewriter lifts `string msg;` above the switch,
        // rewrites the origin to an assignment, and braces every section. The
        // result must still compile (no CS0103).
        const string input
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string msg = "one";
                            return msg;
                        case 2:
                            msg = "two";
                            return msg;
                        default:
                            return "other";
                    }
                }
            }
            """;

        var syntaxNode
            = Rewrite(
                input);

        var switchStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<SwitchStatementSyntax>()
                .Single();

        // Every section is now brace-wrapped.
        foreach (SwitchSectionSyntax section in switchStatementSyntax
            .Sections)
        {
            Assert
                .True(
                    section
                        .Statements is [
                        BlockSyntax
                    ],
                    "after hoisting, every section must be brace-wrapped");
        }

        // `string msg;` was hoisted to a sibling immediately before the switch.
        var methodDeclarationSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(
                    m => m.Identifier.ValueText == "F");

        var bodyStatements
            = methodDeclarationSyntax
                .Body!
                .Statements;

        Assert
            .Equal(
                2,
                bodyStatements
                    .Count);

        var localDeclarationStatementSyntax
            = Assert
                .IsType<LocalDeclarationStatementSyntax>(
                    bodyStatements[0]);

        Assert
            .Equal(
                "string",
                localDeclarationStatementSyntax
                    .Declaration
                    .Type
                    .ToString());

        Assert
            .Equal(
                "msg",
                localDeclarationStatementSyntax
                    .Declaration
                    .Variables
                    .Single()
                    .Identifier
                    .ValueText);

        Assert
            .Null(
                localDeclarationStatementSyntax
                    .Declaration
                    .Variables
                    .Single()
                    .Initializer);

        Assert
            .IsType<SwitchStatementSyntax>(
                bodyStatements[1]);

        // The origin declaration became a plain assignment `msg = "one";`.
        var blockSyntax
            = (BlockSyntax)switchStatementSyntax
                .Sections[0]
                .Statements[0];

        var expressionStatementSyntax
            = Assert
                .IsType<ExpressionStatementSyntax>(
                    blockSyntax
                        .Statements[0]);

        Assert
            .IsType<AssignmentExpressionSyntax>(
                expressionStatementSyntax
                    .Expression);

        AssertCompiles(
            syntaxNode);
    }

    /// <summary>
    /// What binding cannot clear stays as written: a ref struct (in the library or in
    /// the file), a type parameter (it may allow ref structs), an unresolved type.
    /// </summary>
    [Theory]
    [MemberData(nameof(BindingKeepsSources))]
    public void Keeps_A_Named_Type_That_Binding_Does_Not_Clear(
        string shape,
        string source)
    {
        var rewritten
            = RewriteWithModel(
                source);

        var switchStatementSyntax
            = rewritten
                .DescendantNodes()
                .OfType<SwitchStatementSyntax>()
                .Single();

        Assert
            .True(
                switchStatementSyntax
                    .Sections[0]
                    .Statements[0] is LocalDeclarationStatementSyntax,
                shape);
    }

    /// <summary>
    /// Marks the locals binding clears (as the semantic pipeline does), then runs the
    /// rewriter: the path a real format run takes.
    /// </summary>
    private static SyntaxNode RewriteWithModel(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = CSharpCompilation
                .Create(
                    "CaseBodyBraceBinding",
                    [
                        syntaxTree
                    ],
                    PlatformReferences,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary))
                .GetSemanticModel(
                    syntaxTree);

        return new CaseBodyBraceRewriter()
            .Visit(
                CaseBodyBraceRewriter
                    .MarkLocalsSafeToSplit(
                        semanticModel,
                        syntaxTree
                            .GetRoot()));
    }

    [Fact]
    public void Leaves_Already_Braced_Case_Body_Alone()
    {
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                        {
                            break;
                        }
                    }
                }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        Assert
            .Single(
                switchStatementSyntax
                    .Sections[0]
                    .Statements);

        Assert
            .IsType<BlockSyntax>(
                switchStatementSyntax
                    .Sections[0]
                    .Statements[0]);

        // Not double-wrapped.
        var blockSyntax
            = (BlockSyntax)switchStatementSyntax
                .Sections[0]
                .Statements[0];

        Assert
            .IsType<BreakStatementSyntax>(
                blockSyntax
                    .Statements[0]);
    }

    [Fact]
    public void Leaves_Switch_Bare_When_The_Shared_Local_Has_A_Named_Type()
    {
        // A named type may be a ref struct, whose split declaration changes its escape
        // scope; without binding nothing tells, so the switch stays as written.
        const string input
            = """
            class C
            {
                int F(int k)
                {
                    switch (k)
                    {
                        case 1:
                            System.Collections.Generic.List<int> items = new();
                            return items.Count;
                        case 2:
                            items = new();
                            return items.Count;
                        default:
                            return 0;
                    }
                }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        Assert
            .IsType<LocalDeclarationStatementSyntax>(
                switchStatementSyntax
                    .Sections[0]
                    .Statements[0]);
    }

    [Fact]
    public void Leaves_Switch_With_Shared_Var_Local_Unwrapped()
    {
        // `acc` crosses sections but is declared with `var`, which is NOT
        // hoistable (a hoisted `var acc;` is illegal — no initializer to infer
        // from). The rewriter falls back to leaving the whole switch bare.
        const string input
            = """
            class C
            {
                string F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            var acc = "one";
                            return acc;
                        case 2:
                            acc = "two";
                            return acc;
                        default:
                            return "other";
                    }
                }
            }
            """;

        var syntaxNode
            = Rewrite(
                input);

        var switchStatementSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<SwitchStatementSyntax>()
                .Single();

        // No section was wrapped — every section keeps its bare statement list.
        foreach (SwitchSectionSyntax section in switchStatementSyntax
            .Sections)
        {
            Assert
                .False(
                    section
                        .Statements is [
                        BlockSyntax
                    ],
                    "shared var local is not hoistable — switch must stay bare");
        }

        // Nothing was hoisted above the switch.
        var methodDeclarationSyntax
            = syntaxNode
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(
                    m => m.Identifier.ValueText == "F");

        Assert
            .Single(
                methodDeclarationSyntax
                    .Body!
                    .Statements);

        Assert
            .IsType<SwitchStatementSyntax>(
                methodDeclarationSyntax
                    .Body
                    .Statements[0]);

        AssertCompiles(
            syntaxNode);
    }

    /// <summary>
    /// Each source keeps a name in the switch block's shared scope through a form the
    /// compiler sees across sections (or a hoist would break): the rewritten code must
    /// compile. Every input compiles as written, which the test checks first.
    /// </summary>
    [Theory]
    [MemberData(nameof(SharedScopeSources))]
    public void Output_Compiles_When_A_Name_Is_Shared_Across_Sections(
        string shape,
        string source)
    {
        Assert
            .NotEmpty(
                shape);

        AssertCompiles(
            CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot());

        AssertCompiles(
            Rewrite(
                source));
    }

    /// <summary>
    /// Asserts the rewritten tree compiles with no errors — in particular no CS0103
    /// (name does not exist), which is exactly what an unsafe per-section brace
    /// would produce for a cross-section local.
    /// </summary>
    private static void AssertCompiles(
        SyntaxNode root)
    {
        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    "CaseBodyBraceTests",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                root
                                    .NormalizeWhitespace()
                                    .ToFullString())
                    ],
                    PlatformReferences,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var errors
            = cSharpCompilation
                .GetDiagnostics()
                .Where(
                    d => d.Severity == DiagnosticSeverity.Error)
                .ToList();

        Assert
            .True(
                errors.Count == 0,
                "rewritten code must compile; errors: "
                    + string
                        .Join(
                            "; ",
                            errors
                                .Select(
                                    d => d
                                        .ToString())));
    }

    /// <summary>
    /// Code that compiles either way but would mean something else: the rewritten
    /// program must print what the original prints.
    /// </summary>
    [Theory]
    [MemberData(nameof(SameBehaviourSources))]
    public void Rewritten_Program_Behaves_As_The_Original(
        string shape,
        string source)
    {
        Assert
            .NotEmpty(
                shape);

        Assert
            .Equal(
                RunProbe(
                    CSharpSyntaxTree
                        .ParseText(
                            source)
                        .GetRoot()),
                RunProbe(
                    Rewrite(
                        source)));
    }

    /// <summary>
    /// Compiles <paramref name="root"/>, loads it in a collectible context and returns
    /// what <c>Probe.Run()</c> returns.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Test only: the probe assembly is compiled here from source, and the test host is never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = "Test only: Probe.Run is public in source compiled here, and the test host is never trimmed.")]
    private static string RunProbe(
        SyntaxNode root)
    {
        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    "CaseBodyBraceProbe",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                root
                                    .NormalizeWhitespace()
                                    .ToFullString())
                    ],
                    PlatformReferences,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        using MemoryStream memoryStream
            = new();

        var emitResult
            = cSharpCompilation
                .Emit(
                    memoryStream);

        Assert
            .True(
                emitResult
                    .Success,
                string
                    .Join(
                        "; ",
                        emitResult
                            .Diagnostics
                            .Where(
                                d => d.Severity == DiagnosticSeverity.Error)));

        AssemblyLoadContext assemblyLoadContext
            = new(
                null,
                true);

        try
        {
            memoryStream
                .Position
                = 0;

            return (string)assemblyLoadContext
                .LoadFromStream(
                    memoryStream)
                .GetType(
                    "Probe")!
                .GetMethod(
                    "Run")!
                .Invoke(
                    null,
                    null)!;
        }
        finally
        {
            assemblyLoadContext
                .Unload();
        }
    }

    public static TheoryData<string, string> SameBehaviourSources()
        => new()
        {

            {
                "pattern variable vs a field of the same name",
                """
                public class C
                {
                    public string s = "field";

                    public int F(int k, object o)
                    {
                        switch (k)
                        {
                            case 1:
                                if (o is string { Length: > 0 } s)
                                {
                                    return s.Length;
                                }
                                return 1;
                            case 2:
                                s = "local";
                                return s.Length;
                            default:
                                return 0;
                        }
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        var c = new C();
                        var r = c.F(2, null);
                        return r + " " + c.s;
                    }
                }
                """
            },

            {
                "local function vs a method of the same name",
                """
                public class C
                {
                    public string Log() => "method";

                    public string F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                string Log() => "local";
                                return Log();
                            case 2:
                                return Log();
                            default:
                                return "";
                        }
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        return new C().F(2);
                    }
                }
                """
            },

            {
                "nested-block local vs a field of the same name",
                """
                public class C
                {
                    public long x = 10;

                    public int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                {
                                    long x = 1;
                                    return (int)x;
                                }
                            case 2:
                                x = 5;
                                return (int)x;
                            default:
                                return 0;
                        }
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        var c = new C();
                        var r = c.F(2);
                        return r + " " + c.x;
                    }
                }
                """
            },

            {
                "loop-body local captured per iteration",
                """
                public class C
                {
                    public long copy = 0;

                    public int F(int k)
                    {
                        var actions = new System.Collections.Generic.List<System.Func<long>>();
                        switch (k)
                        {
                            case 1:
                                foreach (var i in new[] { 1, 2, 3 })
                                {
                                    long copy = i;
                                    actions.Add(() => copy);
                                }
                                long sum = 0;
                                foreach (var a in actions)
                                {
                                    sum += a();
                                }
                                return (int)sum;
                            case 2:
                                copy = 7;
                                return (int)copy;
                            default:
                                return 0;
                        }
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        return new C().F(1).ToString();
                    }
                }
                """
            },

            {
                "hoist would capture a field write after the switch",
                """
                public class C
                {
                    public long x = 10;

                    public int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                long x = 1;
                                return (int)x;
                            case 2:
                                x = 5;
                                return (int)x;
                        }
                        x = 7;
                        return (int)x;
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        var c = new C();
                        var r = c.F(3);
                        return r + " " + c.x;
                    }
                }
                """
            },

            {
                "nested switch directly in a section",
                """
                public class C
                {
                    public long x = 10;

                    public int F(int k, int j)
                    {
                        switch (k)
                        {
                            case 1:
                                switch (j)
                                {
                                    case 1:
                                        long x = 1;
                                        return (int)x;
                                    case 2:
                                        x = 5;
                                        return (int)x;
                                }
                                return 0;
                            case 2:
                                x = 7;
                                return (int)x;
                            default:
                                return 0;
                        }
                    }
                }

                public static class Probe
                {
                    public static string Run()
                    {
                        var c = new C();
                        var r = c.F(2, 0);
                        return r + " " + c.x;
                    }
                }
                """
            },
        };

    public static TheoryData<string, string> SharedScopeSources()
        => new()
        {

            {
                "local function used by another section",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                int Twice(int v) => v * 2;
                                return Twice(1);
                            case 2:
                                return Twice(2);
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "generic local function called with type arguments",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                T Id<T>(T v) => v;
                                return Id(1);
                            case 2:
                                return Id<int>(2);
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "label targeted from another section",
                """
                class C
                {
                    static int F(int k)
                    {
                        int n = 0;
                        switch (k)
                        {
                            case 1:
                            retry:
                                n++;
                                return n;
                            case 2:
                                if (n < 3)
                                {
                                    goto retry;
                                }
                                return n;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "recursive-pattern variable",
                """
                class C
                {
                    static int F(int k, object o)
                    {
                        switch (k)
                        {
                            case 1:
                                if (o is string { Length: > 0 } s)
                                {
                                    return s.Length;
                                }
                                return 1;
                            case 2:
                                s = "x";
                                return s.Length;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "list-pattern variable",
                """
                class C
                {
                    static int F(int k, int[] xs)
                    {
                        switch (k)
                        {
                            case 1:
                                if (xs is [1, ..] list)
                                {
                                    return list.Length;
                                }
                                return 1;
                            case 2:
                                list = new int[0];
                                return list.Length;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "const local",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                const int Limit = 5;
                                return Limit;
                            case 2:
                                return Limit * 2;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "array-initialized local",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                int[] values = { 1, 2 };
                                return values.Length;
                            case 2:
                                values = new int[3];
                                return values.Length;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "ref local",
                """
                class C
                {
                    static int F(int k, int[] items)
                    {
                        switch (k)
                        {
                            case 1:
                                ref int r = ref items[0];
                                return r;
                            case 2:
                                r = ref items[1];
                                return r;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "stackalloc span",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                System.Span<int> s = stackalloc int[3];
                                return s.Length;
                            case 2:
                                s = new int[2];
                                return s.Length;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "span sliced from a stackalloc buffer",
                """
                class C
                {
                    static int F(int k)
                    {
                        System.Span<int> buffer = stackalloc int[4];
                        switch (k)
                        {
                            case 1:
                                System.Span<int> s = buffer.Slice(1);
                                return s.Length;
                            case 2:
                                s = buffer.Slice(2);
                                return s.Length;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "sibling block declaring the same name",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 1:
                                long x = 1;
                                return (int)x;
                            case 2:
                                x = 5;
                                return (int)x;
                        }
                        {
                            long x = 3;
                            return (int)x;
                        }
                    }
                }
                """
            },

            {
                "const used in another section's when clause",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 0:
                                const int Limit = 5;
                                return Limit;
                            case int n when n > Limit:
                                return n;
                            default:
                                return 0;
                        }
                    }
                }
                """
            },

            {
                "local function used in another section's when clause",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 0:
                                static bool Big(int v) => v > 5;
                                return 0;
                            case int n when Big(n):
                                return n;
                            default:
                                return 1;
                        }
                    }
                }
                """
            },

            {
                "local function used in its own section's when clause",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case int n when Big(n):
                                static bool Big(int v) => v > 5;
                                return n;
                            default:
                                return 1;
                        }
                    }
                }
                """
            },

            {
                "const used as another case constant",
                """
                class C
                {
                    static int F(int k)
                    {
                        switch (k)
                        {
                            case 0:
                                const int Limit = 5;
                                return Limit;
                            case Limit:
                                return 9;
                            default:
                                return 1;
                        }
                    }
                }
                """
            },
        };

    [Fact]
    public void Wraps_Bare_Case_Body_In_Block()
    {
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            G();
                            break;
                        default:
                            break;
                    }
                }
                void G() { }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        foreach (SwitchSectionSyntax section in switchStatementSyntax
            .Sections)
        {
            Assert
                .Single(
                    section
                        .Statements);

            Assert
                .IsType<BlockSyntax>(
                    section
                        .Statements[0]);
        }
    }

    [Fact]
    public void Wraps_Sections_Whose_Loop_Variables_Share_A_Name()
    {
        // A foreach variable lives in its loop: the two `item`s share no scope.
        const string input
            = """
            class C
            {
                int F(int k, int[] xs)
                {
                    var total = 0;
                    switch (k)
                    {
                        case 1:
                            foreach (var item in xs)
                            {
                                total += item;
                            }
                            return total;
                        case 2:
                            foreach (var item in xs)
                            {
                                total -= item;
                            }
                            return total;
                        default:
                            return 0;
                    }
                }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        Assert
            .All(
                switchStatementSyntax
                    .Sections,
                section => Assert
                    .IsType<BlockSyntax>(
                        Assert
                            .Single(
                                section
                                    .Statements)));
    }

    [Fact]
    public void Wraps_Switch_Whose_Locals_Stay_Within_Their_Section()
    {
        // A local declared and used only inside its own section is safe to wrap.
        const string input
            = """
            class C
            {
                void F(int n)
                {
                    switch (n)
                    {
                        case 1:
                            string a = "one";
                            G(a);
                            break;
                        case 2:
                            string b = "two";
                            G(b);
                            break;
                    }
                }
                void G(string s) { }
            }
            """;

        var switchStatementSyntax
            = RewriteAndGetSwitch(
                input);

        foreach (SwitchSectionSyntax section in switchStatementSyntax
            .Sections)
        {
            Assert
                .Single(
                    section
                        .Statements);

            Assert
                .IsType<BlockSyntax>(
                    section
                        .Statements[0]);
        }
    }

    private static SwitchStatementSyntax RewriteAndGetSwitch(
        string source)
        => Rewrite(
            source)
            .DescendantNodes()
            .OfType<SwitchStatementSyntax>()
            .Single();

    private static SyntaxNode Rewrite(
        string source)
        => new CaseBodyBraceRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot());
}
