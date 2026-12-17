using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// The universe holds every project that can call a method the reorder changes. Before
/// 2026-12-14 two layouts hid a consumer, and the reorder left its calls in the old order:
/// a folder with its own narrow solution (the nearest solution won over the outer one that
/// lists the consumer), and a consumer no solution lists (with no solution the reference
/// graph only leads down, from a project to what it references).
/// </summary>
public sealed class SolutionLocatorConsumerTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-locator-consumers-")
            .FullName;

    [Fact]
    public void A_Consumer_No_Solution_Lists_Is_Found_In_The_Repository()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _root,
                        ".git"));

        var lib
            = Project(
                "lib/Lib.csproj");

        var app
            = Project(
                "app/App.csproj",
                "../lib/Lib.csproj");

        var scope
            = SolutionLocator
                .Locate(
                    [
                        Source(
                            "lib/Calc.cs")
                    ]);

        Assert
            .Contains(
                lib,
                scope
                    .ProjectPaths);

        Assert
            .Contains(
                app,
                scope
                    .ProjectPaths);

        Assert
            .Equal(
                [
                    app
                ],
                scope
                    .AddedByRepositoryScan);
    }

    [Fact]
    public void A_Consumer_The_Solution_Does_Not_List_Is_Found_Beside_It()
    {
        var lib
            = Project(
                "lib/Lib.csproj");

        var tool
            = Project(
                "tools/Tool/Tool.csproj",
                "../../lib/Lib.csproj");

        Solution(
            "Lib.slnx",
            "lib/Lib.csproj");

        var scope
            = SolutionLocator
                .Locate(
                    [
                        Source(
                            "lib/Calc.cs")
                    ]);

        Assert
            .Equal(
                [
                    lib,
                    tool
                ],
                scope
                    .ProjectPaths);
    }

    [Fact]
    public void A_Linked_Folder_Does_Not_List_A_Consumer_Twice()
    {
        if (!OperatingSystem.IsLinux()
            && !OperatingSystem.IsMacOS())
        {
            return;
        }

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _root,
                        ".git"));

        var lib
            = Project(
                "lib/Lib.csproj");

        var app
            = Project(
                "app/App.csproj",
                "../lib/Lib.csproj");

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _root,
                        "linked"));

        Directory
            .CreateSymbolicLink(
                Path
                    .Combine(
                        _root,
                        "linked",
                        "app"),
                Path
                    .Combine(
                        "..",
                        "app"));

        var scope
            = SolutionLocator
                .Locate(
                    [
                        Source(
                            "lib/Calc.cs")
                    ]);

        Assert
            .Equal(
                [
                    lib,
                    app
                ],
                scope
                    .ProjectPaths);
    }

    [Fact]
    public void A_Project_With_No_Path_To_The_Scope_Stays_Out()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _root,
                        ".git"));

        var lib
            = Project(
                "lib/Lib.csproj");

        Project(
            "other/Other.csproj");

        Project(
            "lib/obj/Stale/Stale.csproj",
            "../../Lib.csproj");

        Project(
            ".hidden/Hidden.csproj",
            "../lib/Lib.csproj");

        var scope
            = SolutionLocator
                .Locate(
                    [
                        Source(
                            "lib/Calc.cs")
                    ]);

        Assert
            .Equal(
                [
                    lib
                ],
                scope
                    .ProjectPaths);
    }

    [Fact]
    public void An_Outer_Solution_Listing_The_Owner_Brings_Its_Consumers()
    {
        var lib
            = Project(
                "lib/Lib.csproj");

        var app
            = Project(
                "app/App.csproj",
                "../lib/Lib.csproj");

        Solution(
            "All.slnx",
            "lib/Lib.csproj",
            "app/App.csproj");

        Solution(
            "lib/Lib.slnx",
            "Lib.csproj");

        var scope
            = SolutionLocator
                .Locate(
                    [
                        Source(
                            "lib/Calc.cs")
                    ]);

        Assert
            .Equal(
                Path
                    .Combine(
                        _root,
                        "All.slnx"),
                scope
                    .SolutionPath);

        Assert
            .Equal(
                [
                    app,
                    lib
                ],
                scope
                    .ProjectPaths
                    .Order(
                        StringComparer.Ordinal));
    }

    private string Project(
        string relativePath,
        params string[] references)
    {
        var path
            = Path
                .Combine(
                    _root,
                    relativePath);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        path)!);

        File
            .WriteAllText(
                path,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                {string
                    .Concat(
                        references
                            .Select(
                                reference => $"""    <ProjectReference Include="{reference}" />{"\n"}"""))}  </ItemGroup>
                </Project>
                """);

        return path;
    }

    private void Solution(
        string relativePath,
        params string[] projects)
        => File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        relativePath),
                $"""
                <Solution>
                {string
                    .Concat(
                        projects
                            .Select(
                                project => $"""  <Project Path="{project}" />{"\n"}"""))}</Solution>
                """);

    private string Source(
        string relativePath)
    {
        var path
            = Path
                .Combine(
                    _root,
                    relativePath);

        File
            .WriteAllText(
                path,
                "class Calc { }");

        return path;
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);
}
