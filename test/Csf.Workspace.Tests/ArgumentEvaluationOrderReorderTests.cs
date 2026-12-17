using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// C# evaluates a call's arguments in the order they are written, named or not. Until
/// 2026-12-14 the reorder moved the arguments of every call it rewrote, so a call whose
/// arguments each run code computed something else once rewritten:
/// <c>Area(reader.Next(), reader.Next())</c> passed width 1 and height 2, and after the
/// parameters swapped to (height, width) the rewritten <c>Area(reader.Next(), reader.Next())</c>
/// passed width 2 and height 1, with a clean build. Such a call now keeps the order of the
/// family it calls; a call whose arguments may run in either order is still rewritten.
/// </summary>
public sealed class ArgumentEvaluationOrderReorderTests
{
    private const string Reader
        = """
        public sealed class Reader
        {
            private int _next;

            public int Next() => ++_next;
        }
        """;

    private const string Shapes
        = """
        public static class Shapes
        {
            public static string Area(int width, int height) => $"{width}x{height}";
        }
        """;

    [Fact]
    public void A_Base_Constructor_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public sealed class Tile : Rect
            {
                public Tile(Reader reader) : base(reader.Next(), reader.Next()) { }
            }
            """,
            """
            public class Rect
            {
                public Rect(int width, int height) { }
            }
            """);
    }

    [Fact]
    public void A_Call_From_Another_Project_To_An_Override_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        Assert
            .True(
                PlanAcrossProjects(
                    """
                    public static class Use
                    {
                        public static string Run(Reader reader, Derived shape) => shape.Area(reader.Next(), reader.Next());
                    }
                    """,
                    """
                    public class Base
                    {
                        public virtual string Area(int width, int height) => "";
                    }

                    public class Derived : Base
                    {
                        public override string Area(int width, int height) => "";
                    }
                    """)
                    .IsEmpty);
    }

    [Fact]
    public void A_Call_From_Another_Project_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        Assert
            .True(
                PlanAcrossProjects(
                    """
                    public static class Use
                    {
                        public static string Run(Reader reader) => Shapes.Area(reader.Next(), reader.Next());
                    }
                    """,
                    Shapes)
                    .IsEmpty);
    }

    // Lib declares the family; App, which references Lib, holds the only call.
    private static WholeSetReorderPlan PlanAcrossProjects(
        string appSource,
        string libSource)
    {
        var libCompilation
            = CSharpCompilation
                .Create(
                    "Lib",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                libSource,
                                path: "/repo/Lib/Shapes.cs")
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation
                .Create(
                    "App",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                $"{appSource}\n{Reader}",
                                path: "/repo/App/Use.cs")
                    ],
                    FileSetCompilation
                        .Create(
                            [])
                        .References
                        .Append(
                            libCompilation
                                .ToMetadataReference()),
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        return WholeSetReorderPlanBuilder
            .Build(
                [
                    ProjectCompilationFactory
                        .Of(
                            libCompilation,
                            "/repo/Lib/Lib.csproj",
                            new TargetFramework(
                                "net9.0")),
                    ProjectCompilationFactory
                        .Of(
                            appCompilation,
                            "/repo/App/App.csproj",
                            new TargetFramework(
                                "net9.0"))
                ],
                []);
    }

    [Fact]
    public void A_Call_Whose_Arguments_Convert_By_User_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run() => Sized.Area(1, 2);
            }
            """,
            """
            using System.Collections.Generic;

            public static class Log
            {
                public static readonly List<string> Lines = new();
            }

            public readonly struct Width
            {
                public static implicit operator Width(int value)
                {
                    Log.Lines.Add("width");
                    return default;
                }
            }

            public readonly struct Height
            {
                public static implicit operator Height(int value)
                {
                    Log.Lines.Add("height");
                    return default;
                }
            }

            public static class Sized
            {
                public static string Area(Width width, Height height) => "";
            }
            """);
    }

    [Fact]
    public void A_Call_Whose_Arguments_Run_User_Defined_Operators_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run(Meters a, Meters b, Meters c, Meters d) => Lengths.Area(a + b, c + d);
            }
            """,
            """
            using System.Collections.Generic;

            public readonly struct Meters(int value)
            {
                public static readonly List<int> Sums = new();

                public static Meters operator +(Meters left, Meters right)
                {
                    Sums.Add(left.Value);
                    return new Meters(left.Value + right.Value);
                }

                public int Value { get; } = value;
            }

            public static class Lengths
            {
                public static string Area(Meters width, Meters height) => "";
            }
            """);
    }

    [Fact]
    public void A_Call_Whose_Field_Argument_Another_Argument_Changes_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public sealed class Counter
            {
                private int _count;

                public string Run() => Shapes.Area(_count, Bump());

                private int Bump() => ++_count;
            }
            """,
            Shapes);
    }

    [Fact]
    public void A_Call_Whose_Named_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run(Reader reader) => Shapes.Area(width: reader.Next(), height: reader.Next());
            }
            """,
            Shapes);
    }

    [Fact]
    public void A_Call_Whose_Positional_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run(Reader reader) => Shapes.Area(reader.Next(), reader.Next());
            }
            """,
            Shapes);
    }

    [Fact]
    public void A_Call_Whose_Property_Argument_Another_Argument_Changes_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public sealed class Box
            {
                public int Width { get; private set; }

                public string Run() => Shapes.Area(Width, Grow());

                private int Grow() => ++Width;
            }
            """,
            Shapes);
    }

    [Fact]
    public void A_Constructor_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static Rect Explicit(Reader reader) => new Rect(reader.Next(), reader.Next());
            }
            """,
            """
            public sealed class Rect
            {
                public Rect(int width, int height) { }
            }
            """);
    }

    [Fact]
    public void A_Primary_Constructor_Base_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public sealed class Tile(Reader reader) : Rect(reader.Next(), reader.Next());
            """,
            """
            public class Rect
            {
                public Rect(int width, int height) { }
            }
            """);
    }

    [Fact]
    public void A_Reduced_Extension_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run(Reader reader) => reader.Area(reader.Next(), reader.Next());
            }
            """,
            """
            public static class Sizes
            {
                public static string Area(this Reader reader, int width, int height) => "";
            }
            """);
    }

    [Fact]
    public void A_Static_Form_Extension_Block_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static string Run(Reader reader) => Sizes.Area(reader, reader.Next(), reader.Next());
            }
            """,
            """
            public static class Sizes
            {
                extension(Reader reader)
                {
                    public string Area(int width, int height) => "";
                }
            }
            """);
    }

    [Fact]
    public void A_Target_Typed_Constructor_Call_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static Rect Implicit(Reader reader) => new(reader.Next(), reader.Next());
            }
            """,
            """
            public sealed class Rect
            {
                public Rect(int width, int height) { }
            }
            """);
    }

    [Fact]
    public void A_With_Element_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        AssertKeptAsWritten(
            """
            public static class Use
            {
                public static Bag Make(Reader reader) => [with(reader.Next(), reader.Next()), 5];
            }
            """,
            """
            using System.Collections.Generic;

            public class Bag : List<int>
            {
                public Bag(int width, int height) { }
            }
            """);
    }

    [Fact]
    public void An_Indexer_Whose_Arguments_Run_Code_Keeps_Its_Order()
    {
        // The grid is a field: an element access on a parameter of the enclosing method
        // blocks the indexer by itself, as a positional read of a mocked call could (#285).
        AssertKeptAsWritten(
            """
            public static class Use
            {
                private static readonly Grid Shared = new();

                public static int Run(Reader reader) => Shared[reader.Next(), reader.Next()];
            }
            """,
            """
            public sealed class Grid
            {
                public int this[int row, int column] => row * 10 + column;
            }
            """);
    }

    // `declaring` and `calling` + Reader come out exactly as written: the family keeps its order.
    private static void AssertKeptAsWritten(
        string calling,
        string declaring)
    {
        var output
            = Reordered(
                declaring,
                $"{calling}\n{Reader}");

        Assert
            .Equal(
                declaring,
                output[0]);

        Assert
            .Equal(
                $"{calling}\n{Reader}",
                output[1]);
    }

    [Fact]
    public void Arguments_That_Only_Read_Locals_Are_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                public static string Run(int first, int second) => Shapes.Area(second, first);
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    public static string Run(int first, int second) => Shapes.Area(first, second);
                }
                """,
                    Shapes));
    }

    [Fact]
    public void Constant_Arguments_Are_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                public static string Run() => Shapes.Area(2, 1);
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    public static string Run() => Shapes.Area(1, 2);
                }
                """,
                    Shapes));
    }

    [Fact]
    public void Constant_Indexer_Arguments_Are_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                private static readonly Grid Shared = new();

                public static int Run() => Shared[2, 1];
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    private static readonly Grid Shared = new();

                    public static int Run() => Shared[1, 2];
                }
                """,
                    """
                public sealed class Grid
                {
                    public int this[int row, int column] => row * 10 + column;
                }
                """));
    }

    [Fact]
    public void Lambda_Arguments_Are_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                public static int Run(Reader reader) => Lazy.Sum(() => reader.Next() * 2, () => reader.Next());
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    public static int Run(Reader reader) => Lazy.Sum(() => reader.Next(), () => reader.Next() * 2);
                }
                """,
                    """
                using System;

                public static class Lazy
                {
                    public static int Sum(Func<int> width, Func<int> height) => width() * 10 + height();
                }
                """));
    }

    [Fact]
    public void One_Argument_That_Runs_Code_Beside_A_Constant_Is_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                public static string Run(Reader reader) => Shapes.Area(2, reader.Next());
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    public static string Run(Reader reader) => Shapes.Area(reader.Next(), 2);
                }
                """,
                    Shapes));
    }

    [Fact]
    public void Two_Arguments_That_Swap_Past_No_Argument_That_Runs_Code_Are_Reordered()
    {
        Assert
            .Equal(
                """
            public static class Use
            {
                public static string Run(int h, Reader reader, int w) => Boxes.Volume(reader.Next(), h, w);
            }
            """,
                ReorderedCaller(
                    """
                public static class Use
                {
                    public static string Run(int h, Reader reader, int w) => Boxes.Volume(reader.Next(), w, h);
                }
                """,
                    """
                public static class Boxes
                {
                    public static string Volume(int depth, int width, int height) => "";
                }
                """));
    }

    // The caller file without Reader, after a reorder that must reach it.
    private static string ReorderedCaller(
        string calling,
        string declaring)
    {
        var output
            = Reordered(
                declaring,
                $"{calling}\n{Reader}");

        Assert
            .NotEqual(
                declaring,
                output[0]);

        Assert
            .EndsWith(
                $"\n{Reader}",
                output[1]);

        return output[1][..^(Reader.Length + 1)];
    }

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
}
