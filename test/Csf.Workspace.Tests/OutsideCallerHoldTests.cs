using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <c>csf_reorder_parameters = internal</c> (spec § 12): a signature that code outside the
/// repository can call keeps its parameter order, since its callers there are in no project csf
/// loads; every other signature is sorted as before and its calls rewritten. A family reorders
/// whole or not at all, so one member outside code can call holds its interface, its overrides
/// and its implementations with it.
/// </summary>
public sealed class OutsideCallerHoldTests
{
    [Fact]
    public void A_Family_Tied_To_A_Held_One_Holds_The_Next_One_Tied_To_It()
    {
        // Base.Area is tied to the public IOuter.Area by one type and to the internal
        // IInner.Area by another: all three stay. Volume is the same with the two types
        // swapped, so whichever tie is met first, one of the two needs a second pass.
        var (output,
             kept)
            = RunHeld(
                """
                public interface IOuter
                {
                    int Area(int width, string height);
                }

                internal interface IInner
                {
                    int Area(int width, string height);
                }

                public interface IOuterVolume
                {
                    int Volume(int width, string depth);
                }

                internal interface IInnerVolume
                {
                    int Volume(int width, string depth);
                }

                internal class Base
                {
                    public int Area(int width, string height)
                    {
                        return width;
                    }

                    public int Volume(int width, string depth)
                    {
                        return width;
                    }
                }

                internal class First : Base, IOuter, IInnerVolume
                {
                }

                internal class Second : Base, IInner, IOuterVolume
                {
                }
                """);

        Assert.DoesNotContain(
            "string height, int width",
            output);

        Assert.DoesNotContain(
            "string depth, int width",
            output);

        Assert.Equal(
            [
                "M:IOuter.Area(System.Int32,System.String)",
                "M:IOuterVolume.Volume(System.Int32,System.String)",
            ],
            kept);

        AssertCompiles(output);
    }

    [Fact]
    public void A_Generic_Method_That_Implements_An_Interface_For_A_Derived_Type_Is_Held_With_The_Interface()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public interface IScale<T>
                {
                    int Weigh(T item, int count);
                }

                internal class Pan<T>
                {
                    public int Weigh(T item, int count)
                    {
                        return count;
                    }
                }

                internal class Scale : Pan<string>, IScale<string>
                {
                }
                """);

        Assert.DoesNotContain(
            "int count, T item",
            output);

        Assert.Equal(
            [
                "M:IScale`1.Weigh(`0,System.Int32)",
            ],
            kept);

        AssertCompiles(output);
    }

    [Fact]
    public void A_Local_Function_Of_A_Public_Method_Is_Sorted()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public class Scales
                {
                    public int Both()
                    {
                        return Weigh(1, 2);

                        int Weigh(int pears, int apples)
                        {
                            return apples + pears;
                        }
                    }
                }
                """);

        Assert.Contains(
            "int Weigh(int apples, int pears)",
            output);

        Assert.Contains(
            "Weigh(2, 1)",
            output);

        Assert.Empty(kept);
    }

    [Theory]
    [InlineData(
        "public",
        "public",
        true)]
    [InlineData(
        "public",
        "protected",
        true)]
    [InlineData(
        "public",
        "protected internal",
        true)]
    [InlineData(
        "public",
        "internal",
        false)]
    [InlineData(
        "public",
        "private protected",
        false)]
    [InlineData(
        "public",
        "private",
        false)]
    [InlineData(
        "internal",
        "public",
        false)]
    [InlineData(
        "internal",
        "protected",
        false)]
    public void A_Member_Is_Held_Only_Where_Code_Outside_The_Assembly_Can_Call_It(
        string typeAccess,
        string memberAccess,
        bool held)
    {
        var (output,
             kept)
            = RunHeld(
                $$"""
                {{typeAccess}} class Scales
                {
                    {{memberAccess}} int Weigh(int pears, int apples)
                    {
                        return apples + pears;
                    }
                }
                """);

        Assert.Contains(
            held
                ? "Weigh(int pears, int apples)"
                : "Weigh(int apples, int pears)",
            output);

        Assert.Equal(
            held
                ? 1
                : 0,
            kept.Count);
    }

    [Theory]
    [InlineData(
        "public",
        "internal",
        "M:IShape.Area(System.Int32,System.String)")]
    [InlineData(
        "internal",
        "public",
        "M:Base.Area(System.Int32,System.String)")]
    public void A_Method_That_Implements_An_Interface_For_A_Derived_Type_Is_Held_With_The_Interface(
        string interfaceAccess,
        string baseAccess,
        string keptKey)
    {
        // Derived implements IShape.Area through Base.Area, and Base knows nothing of IShape:
        // two families, tied by Derived. With one kept and the other sorted, Derived would
        // no longer implement the interface (CS0535).
        var (output,
             kept)
            = RunHeld(
                $$"""
                {{interfaceAccess}} interface IShape
                {
                    int Area(int width, string height);
                }

                {{baseAccess}} class Base
                {
                    public int Area(int width, string height)
                    {
                        return width;
                    }
                }

                internal class Derived : Base, IShape
                {
                }

                internal static class Use
                {
                    internal static int Run(Base other, IShape shape)
                    {
                        return shape.Area(1, "h") + other.Area(2, "g");
                    }
                }
                """);

        Assert.DoesNotContain(
            "string height, int width",
            output);

        Assert.Contains(
            "shape.Area(1, \"h\") + other.Area(2, \"g\")",
            output);

        // Named as kept is the one outside code can call; the other follows it.
        Assert.Equal(
            [
                keptKey,
            ],
            kept);

        AssertCompiles(output);
    }

    [Theory]
    [InlineData(
        "internal",
        "public",
        "public",
        false)]
    [InlineData(
        "public",
        "private",
        "public",
        false)]
    [InlineData(
        "public",
        "protected",
        "public",
        true)]
    [InlineData(
        "public",
        "public",
        "public",
        true)]
    [InlineData(
        "public",
        "public",
        "internal",
        false)]
    public void A_Nested_Type_Is_Reachable_Only_Through_Every_Type_Around_It(
        string outerAccess,
        string nestedAccess,
        string memberAccess,
        bool held)
    {
        var (output,
             kept)
            = RunHeld(
                $$"""
                {{outerAccess}} class Orchard
                {
                    {{nestedAccess}} class Scales
                    {
                        {{memberAccess}} int Weigh(int pears, int apples)
                        {
                            return apples + pears;
                        }
                    }
                }
                """);

        Assert.Contains(
            held
                ? "Weigh(int pears, int apples)"
                : "Weigh(int apples, int pears)",
            output);

        Assert.Equal(
            held
                ? 1
                : 0,
            kept.Count);
    }

    [Fact]
    public void A_Protected_Method_Holds_Its_Overrides_With_It()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public abstract class Shape
                {
                    protected abstract int Area(int width, int height);

                    internal abstract int Weight(int size, int density);
                }

                internal sealed class Square : Shape
                {
                    protected override int Area(int width, int height)
                    {
                        return width * height;
                    }

                    internal override int Weight(int size, int density)
                    {
                        return size * density;
                    }
                }
                """);

        Assert.DoesNotContain(
            "int height, int width",
            output);

        Assert.DoesNotContain(
            "int size, int density",
            output);

        Assert.Equal(
            [
                "M:Shape.Area(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void A_Public_Constructor_Keeps_Its_Order_And_An_Internal_One_Is_Sorted()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public class Crate
                {
                    public Crate(int pears, int apples)
                    {
                    }

                    internal Crate(string label, int count, bool sealedShut)
                    {
                    }

                    internal static Crate Small()
                    {
                        return new Crate("small", 2, true);
                    }

                    internal static Crate Mixed()
                    {
                        return new Crate(1, 2);
                    }
                }
                """);

        Assert.Contains(
            "public Crate(int pears, int apples)",
            output);

        Assert.Contains(
            "new Crate(1, 2)",
            output);

        Assert.Contains(
            "internal Crate(int count, string label, bool sealedShut)",
            output);

        Assert.Contains(
            "new Crate(2, \"small\", true)",
            output);

        Assert.Equal(
            [
                "M:Crate.#ctor(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void A_Public_Implementation_Holds_Its_Internal_Interface_With_It()
    {
        // The interface is internal, but the class and its method are public: a caller in
        // another repository writes square.Area(2, 3), and the interface member must keep
        // the order its implementation keeps.
        var (output,
             kept)
            = RunHeld(
                """
                internal interface IShape
                {
                    int Area(int width, int height);
                }

                public sealed class Square : IShape
                {
                    public int Area(int width, int height)
                    {
                        return width * height;
                    }
                }

                internal sealed class Circle : IShape
                {
                    public int Area(int width, int height)
                    {
                        return width * height * 3;
                    }
                }
                """);

        Assert.DoesNotContain(
            "int height, int width",
            output);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void A_Public_Indexer_Keeps_Its_Order_And_An_Internal_One_Is_Sorted()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public class Grid
                {
                    public int this[int row, int column] => row + column;
                }

                internal class Sheet
                {
                    internal int this[int row, int column] => row + column;

                    internal int Corner()
                    {
                        return this[1, 2];
                    }
                }
                """);

        Assert.Contains(
            "public int this[int row, int column]",
            output);

        Assert.Contains(
            "internal int this[int column, int row]",
            output);

        Assert.Contains(
            "this[2, 1]",
            output);

        Assert.Equal(
            [
                "P:Grid.Item(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void A_Public_Interface_Holds_Its_Internal_Implementation_With_It()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public interface IShape
                {
                    int Area(int width, int height);
                }

                internal sealed class Square : IShape
                {
                    public int Area(int width, int height)
                    {
                        return width * height;
                    }

                    internal int Unit()
                    {
                        return Area(1, 2);
                    }
                }
                """);

        Assert.DoesNotContain(
            "int height, int width",
            output);

        Assert.Contains(
            "Area(1, 2)",
            output);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void A_Public_Interface_In_One_Project_Holds_Its_Implementation_In_Another()
    {
        OutsideCallerHold outsideCallerHold
            = new();

        var plan
            = PlanAcrossProjects(
                appSource: """
                    internal sealed class Square : IShape
                    {
                        public int Area(int width, int height) => width * height;

                        internal int Unit() => Area(1, 2);
                    }
                    """,
                libSource: """
                    public interface IShape
                    {
                        int Area(int width, int height);
                    }

                    internal interface IInner
                    {
                        int Volume(int width, int depth);
                    }

                    internal sealed class Cube : IInner
                    {
                        public int Volume(int width, int depth) => width * depth;
                    }
                    """,
                outsideCallerHold: outsideCallerHold);

        Assert.Equal(
            [
                "M:IInner.Volume(System.Int32,System.Int32)",
            ],
            plan.FamilyKeys);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.Int32)",
            ],
            outsideCallerHold.KeptFamilyKeys);
    }

    [Fact]
    public void A_Public_Method_Keeps_Its_Order_And_An_Internal_One_Beside_It_Is_Sorted()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public static class Files
                {
                    public static string Move(string source, string destination)
                    {
                        return source + "->" + destination;
                    }

                    internal static string Glue(string tail, string head)
                    {
                        return head + tail;
                    }
                }

                internal static class Use
                {
                    internal static string Run()
                    {
                        return Files.Move("from", "to") + Files.Glue("b", "a");
                    }
                }
                """);

        Assert.Contains(
            "Move(string source, string destination)",
            output);

        Assert.Contains(
            "Files.Move(\"from\", \"to\")",
            output);

        Assert.Contains(
            "Glue(string head, string tail)",
            output);

        Assert.Contains(
            "Files.Glue(\"a\", \"b\")",
            output);

        Assert.Equal(
            [
                "M:Files.Move(System.String,System.String)",
            ],
            kept);
    }

    [Fact]
    public void A_Tie_Made_In_Another_Project_Holds_Across_Both()
    {
        // App's Derived implements App's internal IShape through Lib's public Base.Area.
        OutsideCallerHold outsideCallerHold
            = new();

        const string libSource
            = """
            public class Base
            {
                public int Area(int width, string height) => width;
            }
            """;

        const string appSource
            = """
            internal interface IShape
            {
                int Area(int width, string height);
            }

            internal class Derived : Base, IShape
            {
            }
            """;

        Assert.Equal(
            [
                "M:Base.Area(System.Int32,System.String)",
                "M:IShape.Area(System.Int32,System.String)",
            ],
            PlanAcrossProjects(
                appSource: appSource,
                libSource: libSource,
                outsideCallerHold: null)
                .FamilyKeys
                .Order(StringComparer.Ordinal));

        Assert.Empty(
            PlanAcrossProjects(
                appSource,
                libSource,
                outsideCallerHold)
                .FamilyKeys);

        Assert.Equal(
            [
                "M:Base.Area(System.Int32,System.String)",
            ],
            outsideCallerHold.KeptFamilyKeys);
    }

    [Fact]
    public void A_Type_That_Lists_An_Interface_Again_Ties_It_To_The_Method_It_Finds()
    {
        // Base implements IShape.Area explicitly, so Middle.Area is a family of its own. Derived
        // lists IShape again, and the interface is mapped anew from Derived down: to
        // Middle.Area. With the interface kept and Middle.Area sorted, the code would still
        // compile, and a call through the interface would reach Base's method instead.
        var (output,
             kept)
            = RunHeld(
                """
                public interface IShape
                {
                    int Area(int width, string height);
                }

                internal class Base : IShape
                {
                    int IShape.Area(int width, string height)
                    {
                        return 0;
                    }
                }

                internal class Middle : Base
                {
                    public int Area(int width, string height)
                    {
                        return width;
                    }
                }

                internal class Derived : Middle, IShape
                {
                }
                """);

        Assert.DoesNotContain(
            "string height, int width",
            output);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.String)",
            ],
            kept);

        AssertCompiles(output);
    }

    [Fact]
    public void An_Explicit_Implementation_Goes_By_The_Member_It_Implements()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public interface IOpen
                {
                    int Area(int width, int height);
                }

                internal interface IClosed
                {
                    int Volume(int width, int depth);
                }

                public sealed class Box : IOpen, IClosed
                {
                    int IOpen.Area(int width, int height)
                    {
                        return width * height;
                    }

                    int IClosed.Volume(int width, int depth)
                    {
                        return width * depth;
                    }
                }
                """);

        Assert.Contains(
            "IOpen.Area(int width, int height)",
            output);

        Assert.Contains(
            "IClosed.Volume(int depth, int width)",
            output);

        Assert.Equal(
            [
                "M:IOpen.Area(System.Int32,System.Int32)",
            ],
            kept);
    }

    [Fact]
    public void An_Indexer_That_Implements_An_Interface_For_A_Derived_Type_Is_Held_With_The_Interface()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public interface IGrid
                {
                    int this[int row, string column] { get; }
                }

                internal class Sheet
                {
                    public int this[int row, string column] => row;
                }

                internal class Table : Sheet, IGrid
                {
                }
                """);

        Assert.DoesNotContain(
            "string column, int row",
            output);

        Assert.Equal(
            [
                "P:IGrid.Item(System.Int32,System.String)",
            ],
            kept);

        AssertCompiles(output);
    }

    [Fact]
    public void An_Internal_Family_Is_Sorted_Whole()
    {
        var (output,
             kept)
            = RunHeld(
                """
                internal interface IShape
                {
                    int Area(int width, int height);
                }

                internal sealed class Square : IShape
                {
                    public int Area(int width, int height)
                    {
                        return width * height;
                    }

                    internal int Unit()
                    {
                        return Area(1, 2);
                    }
                }
                """);

        Assert.DoesNotContain(
            "int width, int height",
            output);

        Assert.Contains(
            "Area(2, 1)",
            output);

        Assert.Empty(kept);
    }

    [Fact]
    public void An_Internal_Overload_That_Would_Sort_Into_The_Kept_Signature_Stays_As_Written()
    {
        // Sorted, the internal overload would read Send(string area, int zone): the types of
        // the public one, which stays. The gate tests a candidate against its overloads as
        // written, so the hold leaves no pair that reads alike; neither would have moved,
        // and neither is named as kept.
        var (output,
             kept)
            = RunHeld(
                """
                public class Post
                {
                    public void Send(string to, int count)
                    {
                    }

                    internal void Send(int zone, string area)
                    {
                    }

                    internal void Both()
                    {
                        Send("a", 1);
                        Send(1, "a");
                    }
                }
                """);

        Assert.Contains(
            "Send(string to, int count)",
            output);

        Assert.Contains(
            "Send(int zone, string area)",
            output);

        Assert.Empty(kept);

        AssertCompiles(output);
    }

    [Fact]
    public void Only_What_The_Reorder_Would_Have_Moved_Is_Named_As_Kept()
    {
        // Sorted is already in order; Grouped is taken as a method group, which keeps it as
        // written under every value of the key. Neither is the hold's doing.
        var (output,
             kept)
            = RunHeld(
                """
                using System;

                public static class Files
                {
                    public static string Sorted(string destination, string source)
                    {
                        return source + destination;
                    }

                    public static string Grouped(string source, string destination)
                    {
                        return source + destination;
                    }

                    public static string Move(string source, string destination)
                    {
                        return source + destination;
                    }

                    internal static Func<string, string, string> Group()
                    {
                        return Grouped;
                    }
                }
                """);

        Assert.Contains(
            "Grouped(string source, string destination)",
            output);

        Assert.Equal(
            [
                "M:Files.Move(System.String,System.String)",
            ],
            kept);
    }

    [Fact]
    public void Two_Internal_Families_A_Derived_Type_Ties_Together_Are_Sorted_Alike()
    {
        var (output,
             kept)
            = RunHeld(
                """
                internal interface IShape
                {
                    int Area(int width, string height);
                }

                internal class Base
                {
                    public int Area(int width, string height)
                    {
                        return width;
                    }
                }

                internal class Derived : Base, IShape
                {
                }
                """);

        Assert.DoesNotContain(
            "int width, string height",
            output);

        Assert.Empty(kept);

        AssertCompiles(output);
    }

    [Fact]
    public void What_Is_Left_Compiles_With_Kept_And_Sorted_Signatures_Side_By_Side()
    {
        var (output,
             kept)
            = RunHeld(
                """
                public interface IShape
                {
                    int Area(int width, int height);
                }

                public abstract class Shape : IShape
                {
                    protected Shape(string name, int corners)
                    {
                    }

                    public abstract int Area(int width, int height);

                    internal static int Scale(int size, int by)
                    {
                        return size * by;
                    }
                }

                internal sealed class Square : Shape
                {
                    internal Square(string name, int corners)
                        : base(name, corners)
                    {
                    }

                    public override int Area(int width, int height)
                    {
                        return Scale(width, height);
                    }

                    internal static Square Unit()
                    {
                        return new Square("unit", 4);
                    }
                }
                """);

        Assert.Contains(
            "protected Shape(string name, int corners)",
            output);

        Assert.Contains(
            ": base(name, corners)",
            output);

        Assert.Contains(
            "internal Square(int corners, string name)",
            output);

        Assert.Contains(
            "new Square(4, \"unit\")",
            output);

        Assert.Contains(
            "Scale(int by, int size)",
            output);

        Assert.Contains(
            "Scale(height, width)",
            output);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.Int32)",
                "M:Shape.#ctor(System.String,System.Int32)",
            ],
            kept);

        AssertCompiles(output);
    }

    private static (string Output, IReadOnlyCollection<string> Kept) RunHeld(
        string source)
    {
        OutsideCallerHold outsideCallerHold
            = new();

        var output
            = WholeSetParameterReorder.Run(
                files: [
                    new WholeSetParameterReorder.FileText(
                        "a.cs",
                        source),
                ],
                outsideCallerHold: outsideCallerHold)[0]
                .Source;

        return (output,
                outsideCallerHold.KeptFamilyKeys);
    }

    private static void AssertCompiles(
        string source)
    {
        var errors
            = CSharpCompilation.Create(
                "OutsideCallerHoldTests",
                [
                    CSharpSyntaxTree.ParseText(source),
                ],
                FileSetCompilation.Create([])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary))
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Severity
                        == DiagnosticSeverity.Error)
                .ToList();

        Assert.True(
            errors.Count == 0,
            "rewritten code must compile; errors: "
                + string.Join(
                    "; ",
                    errors.Select(diagnostic => diagnostic.ToString())));
    }

    [Fact]
    public void Without_The_Hold_A_Public_Method_Is_Sorted_As_Before()
    {
        var output
            = WholeSetParameterReorder.Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "a.cs",
                        """
                        public static class Files
                        {
                            public static string Move(string source, string destination)
                            {
                                return source + "->" + destination;
                            }
                        }
                        """),
                ])[0]
                .Source;

        Assert.Contains(
            "Move(string destination, string source)",
            output);
    }

    [Fact]
    public void Without_The_Hold_Both_Projects_Families_Are_Planned()
    {
        var plan
            = PlanAcrossProjects(
                appSource: """
                    internal sealed class Square : IShape
                    {
                        public int Area(int width, int height) => width * height;
                    }
                    """,
                libSource: """
                    public interface IShape
                    {
                        int Area(int width, int height);
                    }
                    """,
                outsideCallerHold: null);

        Assert.Equal(
            [
                "M:IShape.Area(System.Int32,System.Int32)",
            ],
            plan.FamilyKeys);
    }

    // Lib declares libSource; App, which references Lib, declares appSource.
    private static WholeSetReorderPlan PlanAcrossProjects(
        string appSource,
        string libSource,
        OutsideCallerHold? outsideCallerHold)
    {
        var libCompilation
            = CSharpCompilation.Create(
                "Lib",
                [
                    CSharpSyntaxTree.ParseText(
                        libSource,
                        path: "/repo/Lib/Shapes.cs"),
                ],
                FileSetCompilation.Create([])
                    .References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var appCompilation
            = CSharpCompilation.Create(
                "App",
                [
                    CSharpSyntaxTree.ParseText(
                        appSource,
                        path: "/repo/App/Square.cs"),
                ],
                FileSetCompilation.Create([])
                    .References
                    .Append(libCompilation.ToMetadataReference()),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        return WholeSetReorderPlanBuilder.Build(
            [
                ProjectCompilationFactory.Of(
                    libCompilation,
                    "/repo/Lib/Lib.csproj",
                    new TargetFramework("net9.0")),
                ProjectCompilationFactory.Of(
                    appCompilation,
                    "/repo/App/App.csproj",
                    new TargetFramework("net9.0")),
            ],
            [],
            outsideCallerHold: outsideCallerHold);
    }
}
