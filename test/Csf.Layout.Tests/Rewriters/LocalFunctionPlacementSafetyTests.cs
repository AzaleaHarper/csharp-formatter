using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Programs in which a local function's name also means something else, or in which the
/// statement that first uses it stands above a variable it mentions. Each compiles before and
/// after the placement, and the placement is the one written here.
/// </summary>
public sealed class LocalFunctionPlacementSafetyTests
{
    private const string Frame
        = """
        using System;
        using System.Linq;

        public class Run
        {
            public const int Size = 1;

            public Box Inner = new();
        }

        public record Box
        {
            public int Run { get; set; }

            public int Width { get; set; }
        }

        public class Outer
        {
            public Box Run { get; set; } = new();
        }

        public class Server
        {
            public int Run() => 1;
        }

        public class Program
        {
            private static int extra = 1;

            public static int Take(int Run) => Run;

            public static unsafe int Main(Server server)
            {
                BODY
            }
        }
        """;

    // Name, the method's body before, and after.
    public static TheoryData<string, string, string> Bodies
        => new()
        {
            {
                "A Member After A Dot",
                """
                var first = server.Run();
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = server.Run();
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member After A Question Mark And A Dot",
                """
                var first = server?.Run() ?? 0;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = server?.Run() ?? 0;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Type After Two Colons",
                """
                var first = global::Run.Size;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = global::Run.Size;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Type",
                """
                Run made = new();
                var first = made.Inner.Width;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Run made = new();
                var first = made.Inner.Width;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Named Argument",
                """
                var first = Take(Run: 1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = Take(Run: 1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member An Initializer Sets",
                """
                var first = new Box { Run = 1 }.Width;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = new Box { Run = 1 }.Width;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member A With Expression Sets",
                """
                var first = (new Box() with { Run = 1 }).Width;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = (new Box() with { Run = 1 }).Width;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member Of An Anonymous Object",
                """
                var first = new { Run = 1 }.GetHashCode();
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = new { Run = 1 }.GetHashCode();
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "An Element Of A Tuple",
                """
                var first = (Run: 1, Other: 2).Other;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = (Run: 1, Other: 2).Other;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member A Pattern Names",
                """
                var first = new Box() is { Run: 1 } ? 1 : 0;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = new Box() is { Run: 1 } ? 1 : 0;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Member On The Way Of A Pattern",
                """
                var first = new Outer() is { Run.Width: 1 } ? 1 : 0;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = new Outer() is { Run.Width: 1 } ? 1 : 0;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Label",
                """
                var first = 1;
                if (server is null)
                {
                    goto Run;
                }
                first++;
                Run:
                first++;
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                var first = 1;
                if (server is null)
                {
                    goto Run;
                }
                first++;
                Run:
                first++;
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "The Parameter Of A Lambda",
                """
                Func<int, int> twice = Run => Run * 2;
                var first = twice(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int, int> twice = Run => Run * 2;
                var first = twice(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "The Typed Parameter Of A Lambda",
                """
                Func<int, int> twice = (int Run) => Run * 2;
                var first = twice(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int, int> twice = (int Run) => Run * 2;
                var first = twice(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "The Parameter Of An Anonymous Method",
                """
                Func<int, int> twice = delegate (int Run) { return Run * 2; };
                var first = twice(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int, int> twice = delegate (int Run) { return Run * 2; };
                var first = twice(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Local Of A Lambda",
                """
                Func<int> one = () => { var Run = 1; return Run; };
                var first = one();
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int> one = () => { var Run = 1; return Run; };
                var first = one();
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Loop Variable In A Lambda",
                """
                Func<int> sum = () => { var all = 0; foreach (var Run in new[] { 1 }) { all += Run; } return all; };
                var first = sum();
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int> sum = () => { var all = 0; foreach (var Run in new[] { 1 }) { all += Run; } return all; };
                var first = sum();
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Pattern Variable In A Lambda",
                """
                Func<object, int> size = o => { if (o is int Run) { return Run; } return 0; };
                var first = size(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<object, int> size = o => { if (o is int Run) { return Run; } return 0; };
                var first = size(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "A Switch Section Local In A Lambda",
                """
                Func<int, int> pick = n => { switch (n) { case 1: var Run = 3; return Run; default: return 0; } };
                var first = pick(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int, int> pick = n => { switch (n) { case 1: var Run = 3; return Run; default: return 0; } };
                var first = pick(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "The Parameter Of Another Local Function",
                """
                var first = Other(1);
                var extra = 2;
                return first + Run();
                int Run() => extra;
                int Other(int Run) => Run;
                """,
                """
                int Other(int Run) => Run;
                var first = Other(1);
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "What A Loop That Declares The Name Again Iterates Over",
                """
                var first = nameof(Run).Length;
                int[] extra = [1];
                int Run()
                {
                    foreach (var extra in extra)
                    {
                        return extra;
                    }
                    return 0;
                }
                return first;
                """,
                """
                var first = nameof(Run).Length;
                int[] extra = [1];
                int Run()
                {
                    foreach (var extra in extra)
                    {
                        return extra;
                    }
                    return 0;
                }
                return first;
                """
            },
            {
                "What A Switch That Declares The Name Again Looks At",
                """
                var first = nameof(Run).Length;
                var extra = 1;
                int Run()
                {
                    switch (extra)
                    {
                        case 1:
                            var extra = 3;
                            return extra;
                        default:
                            return 0;
                    }
                }
                return first;
                """,
                """
                var first = nameof(Run).Length;
                var extra = 1;
                int Run()
                {
                    switch (extra)
                    {
                        case 1:
                            var extra = 3;
                            return extra;
                        default:
                            return 0;
                    }
                }
                return first;
                """
            },
            {
                "A Part Of A Type Name Holds Nothing",
                """
                var first = Run();
                var Text = 2;
                int Run()
                {
                    System.Text.StringBuilder text = new();
                    return text.Length;
                }
                return first + Text;
                """,
                """
                int Run()
                {
                    System.Text.StringBuilder text = new();
                    return text.Length;
                }
                var first = Run();
                var Text = 2;
                return first + Text;
                """
            },
            {
                "A Local Function Of A Lambda",
                """
                Func<int> one = () => { int Run() => 3; return Run(); };
                var first = one();
                var extra = 2;
                return first + Run();
                int Run() => extra;
                """,
                """
                Func<int> one = () => { int Run() => 3; return Run(); };
                var first = one();
                var extra = 2;
                int Run() => extra;
                return first + Run();
                """
            },
            {
                "Its Own Caught Exception Of That Name Holds Nothing",
                """
                var first = Run();
                var extra = 2;
                int Run()
                {
                    try
                    {
                        return 1;
                    }
                    catch (Exception extra)
                    {
                        return extra.HResult;
                    }
                }
                return first + extra;
                """,
                """
                int Run()
                {
                    try
                    {
                        return 1;
                    }
                    catch (Exception extra)
                    {
                        return extra.HResult;
                    }
                }
                var first = Run();
                var extra = 2;
                return first + extra;
                """
            },
            {
                "Its Own Type Parameter Of That Name Holds Nothing",
                """
                var first = Run(1);
                var extra = 2;
                int Run<extra>(extra item) => 1;
                return first + extra;
                """,
                """
                int Run<extra>(extra item) => 1;
                var first = Run(1);
                var extra = 2;
                return first + extra;
                """
            },
            {
                "Its Own Pattern Variable Of That Name Holds Nothing",
                """
                var first = Run();
                var extra = 2;
                int Run() => new object() is int extra ? extra : 0;
                return first + extra;
                """,
                """
                int Run() => new object() is int extra ? extra : 0;
                var first = Run();
                var extra = 2;
                return first + extra;
                """
            },
            {
                "A Variable Declared Behind A Label",
                """
                var first = nameof(Run).Length;
                Mark:
                var extra = 2;
                int Run() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                Mark:
                var extra = 2;
                int Run() => extra;
                return first;
                """
            },
            {
                "A Variable The First Use Declares",
                """
                var extra = nameof(Run).Length;
                int Run() => extra;
                return extra;
                """,
                """
                var extra = nameof(Run).Length;
                int Run() => extra;
                return extra;
                """
            },
            {
                "What A Function Above The Variable Calls",
                """
                var first = nameof(Run).Length;
                int Run() => Read();
                var extra = 2;
                int Read() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                int Run() => Read();
                var extra = 2;
                int Read() => extra;
                return first;
                """
            },
            {
                "A Constant Declared After The First Use",
                """
                var first = Run();
                const int extra = 2;
                int Run() => extra;
                return first;
                """,
                """
                var first = Run();
                const int extra = 2;
                int Run() => extra;
                return first;
                """
            },
            {
                "A Constant Declared After The First Use Of Its Caller",
                """
                var first = Run();
                const int extra = 2;
                int Read() => extra;
                int Run() => Read();
                return first;
                """,
                """
                var first = Run();
                const int extra = 2;
                int Read() => extra;
                int Run() => Read();
                return first;
                """
            },
            {
                "A Constant In A Default Value",
                """
                var first = Run();
                const int extra = 2;
                int Run(int size = extra) => size;
                return first;
                """,
                """
                var first = Run();
                const int extra = 2;
                int Run(int size = extra) => size;
                return first;
                """
            },
            {
                "A Variable The Function Only Assigns",
                """
                Run();
                int extra;
                void Run()
                {
                    extra = 1;
                }
                extra = 3;
                return extra;
                """,
                """
                Run();
                int extra;
                void Run()
                {
                    extra = 1;
                }
                extra = 3;
                return extra;
                """
            },
            {
                "A Name Asked For Before The Variable",
                """
                var first = nameof(Run).Length;
                var extra = 2;
                int Run() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                var extra = 2;
                int Run() => extra;
                return first;
                """
            },
            {
                "A Pattern Variable",
                """
                var first = nameof(Run).Length;
                if (new object() is not int extra)
                {
                    return first;
                }
                int Run() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                if (new object() is not int extra)
                {
                    return first;
                }
                int Run() => extra;
                return first;
                """
            },
            {
                "An Out Variable",
                """
                var first = nameof(Run).Length;
                int.TryParse("1", out var extra);
                int Run() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                int.TryParse("1", out var extra);
                int Run() => extra;
                return first;
                """
            },
            {
                "A Deconstructed Variable",
                """
                var first = nameof(Run).Length;
                var (extra, _) = (1, 2);
                int Run() => extra;
                return first;
                """,
                """
                var first = nameof(Run).Length;
                var (extra, _) = (1, 2);
                int Run() => extra;
                return first;
                """
            },
            {
                "A Variable Another Scope Of The Function Declares Too",
                """
                var first = nameof(Run).Length;
                var extra = 2;
                int Run()
                {
                    if (server is null)
                    {
                        var extra = 1;
                        return extra;
                    }
                    return extra;
                }
                return first;
                """,
                """
                var first = nameof(Run).Length;
                var extra = 2;
                int Run()
                {
                    if (server is null)
                    {
                        var extra = 1;
                        return extra;
                    }
                    return extra;
                }
                return first;
                """
            },
            {
                "What The Function Iterates Over",
                """
                var first = nameof(Run).Length;
                int[] extra = [1];
                int Run()
                {
                    foreach (var item in extra)
                    {
                        return item;
                    }
                    return 0;
                }
                return first;
                """,
                """
                var first = nameof(Run).Length;
                int[] extra = [1];
                int Run()
                {
                    foreach (var item in extra)
                    {
                        return item;
                    }
                    return 0;
                }
                return first;
                """
            },
            {
                "Its Own Local Of That Name Holds Nothing",
                """
                var first = Run();
                var extra = 2;
                int Run()
                {
                    var extra = 1;
                    return extra;
                }
                return first + extra;
                """,
                """
                int Run()
                {
                    var extra = 1;
                    return extra;
                }
                var first = Run();
                var extra = 2;
                return first + extra;
                """
            },
            {
                "Its Own Parameter Of That Name Holds Nothing",
                """
                var first = Run(1);
                var extra = 2;
                int Run(int extra) => extra;
                return first + extra;
                """,
                """
                int Run(int extra) => extra;
                var first = Run(1);
                var extra = 2;
                return first + extra;
                """
            },
            {
                "Its Own Loop Variable Of That Name Holds Nothing",
                """
                var first = Run();
                var extra = 2;
                int Run()
                {
                    foreach (var extra in new[] { 1 })
                    {
                        return extra;
                    }
                    return 0;
                }
                return first + extra;
                """,
                """
                int Run()
                {
                    foreach (var extra in new[] { 1 })
                    {
                        return extra;
                    }
                    return 0;
                }
                var first = Run();
                var extra = 2;
                return first + extra;
                """
            },
            {
                "A Member Of That Name Holds Nothing",
                """
                var first = Run(new Box());
                var Width = 2;
                int Run(Box box) => box.Width;
                return first + Width;
                """,
                """
                int Run(Box box) => box.Width;
                var first = Run(new Box());
                var Width = 2;
                return first + Width;
                """
            },
            {
                "What A Function That Stays Calls Follows It",
                """
                var first = Run();
                const int extra = 2;
                int Run() => extra + Plain();
                int Plain() => 1;
                return first;
                """,
                """
                var first = Run();
                const int extra = 2;
                int Plain() => 1;
                int Run() => extra + Plain();
                return first;
                """
            },
        };

    // Statements that keep a variable `extra` to themselves: the function reads the field of
    // that name and goes above them.
    public static TheoryData<string> Confined
        => new()
        {
            "for (var extra = 0; extra < 1; extra++) { }",
            "foreach (var extra in new[] { 1 }) { }",
            "foreach (var (extra, _) in new[] { (1, 2) }) { }",
            "while (server is null && new object() is int extra) { }",
            "do { } while (server is null && new object() is int extra);",
            "using (var extra = new System.IO.MemoryStream()) { }",
            "fixed (char* extra = \"x\") { }",
            "try { } catch when (new object() is int extra) { }",
            "try { } catch (Exception extra) { _ = extra; }",
            "{ var extra = 1; }",
            "_ = new object() switch { int extra => extra, _ => 0 };",
            "Func<int> one = () => { var extra = 1; return extra; };",
            "_ = System.Linq.Enumerable.Count(new object[] { 1 }, o => o is int extra);",
            "var some = from item in new object[] { 1 } where item is int extra select item;",
            "var some = from item in new object[] { 1 } select item is int extra;",
            "if (server is null) int.TryParse(\"1\", out var extra);",
            "if (server is null) { } else int.TryParse(\"1\", out var extra);",
            "if (server is null) { } else if (new object() is int extra) { }",
            "switch (1) { case 1: var extra = 1; break; }",
        };

    private static MetadataReference[] PlatformReferences { get; }
        =
        [
            ..((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(
                    path => MetadataReference.CreateFromFile(path)),
        ];

    [Theory]
    [MemberData(nameof(Confined))]
    public void A_Variable_Of_A_Part_Of_The_Block_Holds_Nothing(
        string statement)
    {
        const string function
            = "int Run() => extra;\n";

        const string use
            = "var first = Run();\n";

        var source
            = Body($"{use}{statement}\n{function}return first;");

        AssertCompiles(
            "before",
            source);

        var placed
            = Place(source);

        AssertCompiles(
            "after",
            placed);

        Assert.Equal(
            Normalized(
                Body($"{function}{use}{statement}\nreturn first;")),
            Normalized(placed));
    }

    [Theory]
    [MemberData(nameof(Bodies))]
    public void What_Compiled_Before_Compiles_After_In_The_Order_Written_Here(
        string name,
        string before,
        string after)
    {
        var source
            = Body(before);

        AssertCompiles(
            $"{name}, before",
            source);

        var placed
            = Place(source);

        AssertCompiles(
            $"{name}, after",
            placed);

        Assert.Equal(
            Normalized(
                Body(after)),
            Normalized(placed));

        Assert.Equal(
            placed,
            Place(placed));
    }

    private static string Body(
        string statements)
        => Frame.Replace(
            "BODY",
            statements,
            StringComparison.Ordinal);

    private static void AssertCompiles(
        string when,
        string source)
    {
        var errors
            = CSharpCompilation.Create(
                "LocalFunctionPlacement",
                [
                    CSharpSyntaxTree.ParseText(source),
                ],
                PlatformReferences,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    allowUnsafe: true))
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Severity
                        == DiagnosticSeverity.Error)
                .ToList();

        Assert.True(
            errors.Count == 0,
            $"{when}: {string.Join("; ", errors)}\n{source}");
    }

    private static string Place(
        string source)
        => new LocalFunctionPlacementRewriter()
            .Visit(
                CSharpSyntaxTree.ParseText(source)
                    .GetRoot())
            .ToFullString();

    private static string Normalized(
        string source)
        => CSharpSyntaxTree.ParseText(source)
            .GetRoot()
            .NormalizeWhitespace()
            .ToFullString();
}
