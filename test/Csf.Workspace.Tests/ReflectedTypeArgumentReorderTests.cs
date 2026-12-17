using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A type argument handed to a type parameter marked <c>[DynamicallyAccessedMembers]</c> is a
/// type the generic reflects over. Before 2026-12-14 the reorder left that out: a middleware
/// registered as <c>UseMiddleware&lt;T&gt;()</c> had its InvokeAsync reordered from
/// (context, configuration) to (configuration, context), built clean, and failed at runtime,
/// because ASP.NET Core requires an HttpContext as the first parameter.
/// </summary>
public sealed class ReflectedTypeArgumentReorderTests
{
    private const string Gate
        = """
        public class Gate
        {
            public string InvokeAsync(object context, string configuration) => "";
        }
        """;

    private const string Pipeline
        = """
        using System.Diagnostics.CodeAnalysis;

        public static class Pipeline
        {
            public static void Use<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.KINDS)] T>() { }
        }
        """;

    [Fact]
    public void A_Call_With_A_Type_Argument_In_An_Inactive_Branch_That_Binds_To_Nothing_Is_Reported()
    {
        // Inactive code never blocks by name (#308): the reorder is made and the call that may
        // reflect over Gate is reported.
        List<InactiveCodeWarning> warnings
            = new();

        var output
            = Reordered(
                Gate,
                """
                class Startup
                {
                    void Build()
                    {
                #if NEVER
                        Registry.Use<Gate>();
                #endif
                    }
                }
                """,
                warnings);

        Assert
            .Contains(
                "InvokeAsync(string configuration, object context)",
                output[0]);

        Assert
            .Contains(
                "hands 'Gate'",
                Assert
                    .Single(
                        warnings)
                    .Message);
    }

    [Fact]
    public void A_Constructor_Of_A_Type_A_Marked_Generic_Reflects_Over_Keeps_Its_Order()
    {
        var output
            = Reordered(
                """
                public class Point
                {
                    public Point(int y, int x) { }
                }
                """,
                Marked("PublicConstructors") + """

                    class Startup
                    {
                        void Build() => Pipeline.Use<Point>();
                    }
                    """);

        Assert
            .Contains(
                "Point(int y, int x)",
                output[0]);
    }

    [Fact]
    public void A_Generic_That_Binds_To_Nothing_Keeps_The_Order_Of_The_Types_It_Spells()
    {
        var output
            = Reordered(
                Gate,
                """
                class Startup
                {
                    void Build() => Registry.Use<Gate>();
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Mark_For_Other_Member_Kinds_Leaves_The_Reorder()
    {
        var output
            = Reordered(
                Gate,
                Marked("PublicFields") + """

                    class Startup
                    {
                        void Build() => Pipeline.Use<Gate>();
                    }
                    """);

        Assert
            .Contains(
                "InvokeAsync(string configuration, object context)",
                output[0]);
    }

    [Fact]
    public void A_Marked_Generic_Called_In_An_Inactive_Branch_Keeps_The_Order_Of_The_Type_It_Reflects_Over()
    {
        var output
            = Reordered(
                Gate,
                Marked("PublicMethods") + """

                    class Startup
                    {
                        void Build()
                        {
                    #if EXTRAS
                            Pipeline.Use<Gate>();
                    #endif
                        }
                    }
                    """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Method_A_Reflected_Type_Inherits_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Gate + """

                    public class DerivedGate : Gate
                    {
                    }
                    """,
                Marked("PublicMethods") + """

                    class Startup
                    {
                        void Build() => Pipeline.Use<DerivedGate>();
                    }
                    """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Method_Of_A_Type_A_Marked_Extension_Method_Reflects_Over_Keeps_Its_Order()
    {
        // `builder.UseIt<Gate>()` is a reduced extension call, as `app.UseMiddleware<T>()` is: the
        // reduced method's type parameters carry no attributes, the method it was reduced from has
        // the mark.
        var output
            = Reordered(
                Gate,
                """
                using System.Diagnostics.CodeAnalysis;

                public sealed class Builder { }

                public static class BuilderExtensions
                {
                    public static Builder UseIt<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] T>(this Builder builder) => builder;
                }

                class Startup
                {
                    void Build(Builder builder) => builder.UseIt<Gate>();
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Method_Of_A_Type_A_Marked_Generic_Method_Reflects_Over_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Gate,
                Marked("PublicMethods") + """

                    class Startup
                    {
                        void Build() => Pipeline.Use<Gate>();
                    }
                    """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Method_Of_A_Type_A_Marked_Generic_Type_Reflects_Over_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Gate,
                """
                using System.Diagnostics.CodeAnalysis;

                class Host<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>
                {
                }

                class Startup
                {
                    object Build() => new Host<Gate>();
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(object context, string configuration)",
                output[0]);
    }

    [Fact]
    public void A_Type_Another_Project_Hands_To_A_Marked_Generic_Keeps_Its_Order()
    {
        Assert
            .True(
                PlanAcrossProjects(
                    Marked("PublicMethods") + """

                        public static class Startup
                        {
                            public static void Build() => Pipeline.Use<Gate>();
                        }
                        """)
                    .IsEmpty,
                "Gate.InvokeAsync must keep its order");
    }

    [Fact]
    public void A_Type_Another_Project_Hands_To_An_Unmarked_Generic_Is_Reordered()
    {
        Assert
            .False(
                PlanAcrossProjects(
                    """
                    public static class Pipeline
                    {
                        public static void Use<T>() { }
                    }

                    public static class Startup
                    {
                        public static void Build() => Pipeline.Use<Gate>();
                    }
                    """)
                    .IsEmpty,
                "Gate.InvokeAsync must be reordered");
    }

    // Lib declares Gate; App, which references Lib, is the other project. App's text spells no
    // member of Gate, so only its type argument can reach Gate.InvokeAsync.
    private static WholeSetReorderPlan PlanAcrossProjects(
        string appSource)
    {
        var libCompilation
            = CSharpCompilation
                .Create(
                    "Lib",
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                Gate,
                                path: "/repo/Lib/Gate.cs")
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
                                appSource,
                                path: "/repo/App/Startup.cs")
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
    public void A_Type_Argument_In_An_Inactive_Branch_That_Is_No_Call_Leaves_The_Reorder()
    {
        var output
            = Reordered(
                Gate,
                """
                class Startup
                {
                #if NEVER
                    System.Collections.Generic.List<Gate> gates;
                #endif
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(string configuration, object context)",
                output[0]);
    }

    [Fact]
    public void A_Type_Argument_Without_The_Mark_Leaves_The_Reorder()
    {
        var output
            = Reordered(
                Gate,
                """
                static class Pipeline
                {
                    public static void Use<T>() { }
                }

                class Startup
                {
                    void Build() => Pipeline.Use<Gate>();
                }
                """);

        Assert
            .Contains(
                "InvokeAsync(string configuration, object context)",
                output[0]);
    }

    [Fact]
    public void An_Indexer_Of_A_Type_A_Marked_Generic_Reflects_Over_Keeps_Its_Order()
    {
        var output
            = Reordered(
                """
                public class Table
                {
                    public int this[string row, int column] => 0;
                }
                """,
                Marked("PublicProperties") + """

                    class Startup
                    {
                        void Build() => Pipeline.Use<Table>();
                    }
                    """);

        Assert
            .Contains(
                "this[string row, int column]",
                output[0]);
    }

    private static string[] Reordered(
        string first,
        string second)
        => Reordered(
            first,
            second,
            null);

    private static string[] Reordered(
        string first,
        string second,
        ICollection<InactiveCodeWarning>? warnings)
        => WholeSetParameterReorder
            .Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "first.cs",
                        first),
                    new WholeSetParameterReorder.FileText(
                        "second.cs",
                        second),
                ],
                warnings)
            .Select(
                file => file
                    .Source)
            .ToArray();

    // The Pipeline class with its Use<T> marked for the given DynamicallyAccessedMemberTypes.
    private static string Marked(
        string kinds)
        => Pipeline
            .Replace(
                "KINDS",
                kinds);
}
