using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <c>typeof(T)</c> hands T to code that can call its members by reflection, passing the
/// arguments in the order of the parameters. Before 2026-12-14 the reorder left that out: a
/// DotLiquid filter registered as <c>Filters = [typeof(T)]</c> was reordered from
/// (context, input, format) to (context, format, input), built clean, and failed at runtime
/// when the template engine passed a DateTimeOffset as the format string.
/// </summary>
public sealed class TypeOfReorderTests
{
    private const string Filters
        = """
        static class Filters
        {
            public static string Format(object input, string format) => input + format;
        }
        """;

    [Fact]
    public void A_Constructor_Of_A_Type_Named_By_Typeof_Keeps_Its_Order()
    {
        var output
            = Reordered(
                """
                class Point
                {
                    public Point(int y, int x) { }
                }
                """,
                """
                using System;

                class Factory
                {
                    object Make() => Activator.CreateInstance(typeof(Point), 1, 2);
                }
                """);

        Assert
            .Contains(
                "Point(int y, int x)",
                output[0]);
    }

    [Fact]
    public void A_Method_A_Type_Named_By_Typeof_Inherits_Keeps_Its_Order()
    {
        var output
            = Reordered(
                """
                class Filters
                {
                    public string Format(object input, string format) => input + format;
                }

                class DateFilters : Filters
                {
                }
                """,
                """
                using System;

                class Templates
                {
                    Type[] Registered() => [typeof(DateFilters)];
                }
                """);

        Assert
            .Contains(
                "Format(object input, string format)",
                output[0]);
    }

    [Fact]
    public void A_Method_Of_A_Type_Named_By_Typeof_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;

                class Templates
                {
                    Type[] Registered() => [typeof(Filters)];
                }
                """);

        Assert
            .Contains(
                "Format(object input, string format)",
                output[0]);
    }

    [Fact]
    public void A_Type_Another_Project_Does_Not_Name_By_Typeof_Is_Reordered()
    {
        Assert
            .False(
                PlanAcrossProjects(
                    """
                    public class Templates
                    {
                        public string Use() => Filters.Format(1, "x");
                    }
                    """)
                    .IsEmpty,
                "Filters.Format must be reordered");
    }

    [Fact]
    public void A_Type_Another_Project_Names_By_Typeof_Keeps_Its_Order()
    {
        Assert
            .True(
                PlanAcrossProjects(
                    """
                    public class Templates
                    {
                        public System.Type[] Registered() => [typeof(Filters)];
                    }
                    """)
                    .IsEmpty,
                "Filters.Format must keep its order");
    }

    // Lib declares the filter type; App, which references Lib, is the other project.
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
                                """
                                public static class Filters
                                {
                                    public static string Format(object input, string format) => input + format;
                                }
                                """,
                                path: "/repo/Lib/Filters.cs")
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
                                path: "/repo/App/Templates.cs")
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
    public void A_Type_Named_By_Typeof_In_An_Attribute_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;

                class HandledByAttribute : Attribute
                {
                    public HandledByAttribute(Type handler) { }
                }

                [HandledBy(typeof(Filters))]
                class Template
                {
                }
                """);

        Assert
            .Contains(
                "Format(object input, string format)",
                output[0]);
    }

    [Fact]
    public void A_Type_Named_By_Typeof_In_An_Inactive_Branch_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;

                class Templates
                {
                #if NEVER
                    Type[] Registered() => [typeof(Filters)];
                #endif
                }
                """);

        Assert
            .Contains(
                "Format(object input, string format)",
                output[0]);
    }

    [Fact]
    public void A_Type_Named_By_Typeof_Through_An_Alias_Keeps_Its_Order()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;
                using F = Filters;

                class Templates
                {
                    Type[] Registered() => [typeof(F)];
                }
                """);

        Assert
            .Contains(
                "Format(object input, string format)",
                output[0]);
    }

    [Fact]
    public void A_Type_No_Typeof_Names_Is_Reordered()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;

                class Templates
                {
                    Type Self() => typeof(Templates);
                    string Use() => Filters.Format(1, "x");
                }
                """);

        Assert
            .Contains(
                "Format(string format, object input)",
                output[0]);
    }

    [Fact]
    public void A_Typeof_Of_Another_Type_In_An_Inactive_Branch_Leaves_The_Reorder()
    {
        var output
            = Reordered(
                Filters,
                """
                using System;

                class Templates
                {
                #if NEVER
                    Type Self() => typeof(Templates);
                #endif
                }
                """);

        Assert
            .Contains(
                "Format(string format, object input)",
                output[0]);
    }

    [Fact]
    public void An_Indexer_Of_A_Type_Named_By_Typeof_Keeps_Its_Order()
    {
        var output
            = Reordered(
                """
                class Grid
                {
                    public int this[int y, int x] => y * 10 + x;
                }
                """,
                """
                using System;

                class Use
                {
                    Type Kind() => typeof(Grid);
                }
                """);

        Assert
            .Contains(
                "this[int y, int x]",
                output[0]);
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
