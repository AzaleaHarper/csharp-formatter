using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A reference csf cannot rewrite blocks the family it reaches, from a project that does not
/// own the family too. The plan keys a family by its root, and until 2026-12-14 such a
/// reference recorded only the key of the member it named: a method group of an override or
/// of an implementation in another project left the family to reorder, and the group then
/// bound to the reordered method by position, or broke that project's build.
/// </summary>
public sealed class CrossProjectReferenceReorderTests
{
    private const string BaseAreaKey
        = "M:Base.Area(System.Int32,System.String)";

    private const string Hierarchy
        = """
        public interface IShape
        {
            string Area(int width, string unit);
        }

        public class Base
        {
            public virtual string Area(int width, string unit) => "";
        }

        public class Derived : Base
        {
            public override string Area(int width, string unit) => "";
        }

        public sealed class Square : IShape
        {
            public string Area(int width, string unit) => "";
        }
        """;

    private const string ShapeAreaKey
        = "M:IShape.Area(System.Int32,System.String)";

    [Fact]
    public void A_Method_Group_Of_An_Implementation_In_Another_Project_Keeps_Its_Order()
    {
        var plan
            = PlanAcrossProjects(
                """
                using System;

                public static class Use
                {
                    public static readonly Func<int, string, string> Area = new Square().Area;
                }
                """);

        Assert
            .DoesNotContain(
                ShapeAreaKey,
                plan
                    .FamilyKeys);

        Assert
            .Contains(
                BaseAreaKey,
                plan
                    .FamilyKeys);
    }

    [Fact]
    public void A_Method_Group_Of_An_Override_In_Another_Project_Keeps_Its_Order()
    {
        var plan
            = PlanAcrossProjects(
                """
                using System;

                public static class Use
                {
                    public static readonly Func<int, string, string> Area = new Derived().Area;
                }
                """);

        Assert
            .DoesNotContain(
                BaseAreaKey,
                plan
                    .FamilyKeys);

        Assert
            .Contains(
                ShapeAreaKey,
                plan
                    .FamilyKeys);
    }

    [Fact]
    public void A_Method_Group_Of_The_Root_In_Another_Project_Keeps_Its_Order()
    {
        Assert
            .DoesNotContain(
                BaseAreaKey,
                PlanAcrossProjects(
                    """
                    using System;

                    public static class Use
                    {
                        public static readonly Func<int, string, string> Area = new Base().Area;
                    }
                    """)
                    .FamilyKeys);
    }

    [Fact]
    public void Families_Another_Project_Does_Not_Reference_Are_Reordered()
    {
        var plan
            = PlanAcrossProjects(
                """
                public static class Use { }
                """);

        Assert
            .Contains(
                BaseAreaKey,
                plan
                    .FamilyKeys);

        Assert
            .Contains(
                ShapeAreaKey,
                plan
                    .FamilyKeys);
    }

    // Lib declares Hierarchy; App, which references Lib, holds the only reference.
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
                                Hierarchy,
                                path: "/repo/Lib/Hierarchy.cs")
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
}
