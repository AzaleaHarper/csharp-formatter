using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// The universe holds every project that can call a method the reorder changes, including a
/// consumer outside a folder's own narrow solution (the outer solution lists it) and a consumer no
/// solution lists (with no solution the reference graph only leads down, from a project to what it
/// references). A hidden consumer would keep its calls in the old order.
/// </summary>
public sealed class SolutionLocatorConsumerTests
    : IDisposable
{
    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-locator-consumers-")
            .FullName;

    [Fact]
    public void A_Consumer_No_Solution_Lists_Is_Found_In_The_Repository()
    {
        Directory.CreateDirectory(
            Path.Combine(
                _root,
                ".git"));

        var lib
            = Project("lib/Lib.csproj");

        var app
            = Project(
                "app/App.csproj",
                "../lib/Lib.csproj");

        var scope
            = SolutionLocator.Locate(
                [
                    Source("lib/Calc.cs"),
                ]);

        Assert.Contains(
            lib,
            scope.ProjectPaths);

        Assert.Contains(
            app,
            scope.ProjectPaths);

        Assert.Equal(
            [
                app,
            ],
            scope.AddedByRepositoryScan);

        Assert.Empty(scope.WithConsumersUnseen);
    }

    [Fact]
    public void A_Consumer_The_Solution_Does_Not_List_Is_Found_Beside_It()
    {
        var lib
            = Project("lib/Lib.csproj");

        var tool
            = Project(
                "tools/Tool/Tool.csproj",
                "../../lib/Lib.csproj");

        Solution(
            "Lib.slnx",
            "lib/Lib.csproj");

        var scope
            = SolutionLocator.Locate(
                [
                    Source("lib/Calc.cs"),
                ]);

        Assert.Equal(
            [
                lib,
                tool,
            ],
            scope.ProjectPaths);
    }

    [Fact]
    public void A_Linked_Folder_Does_Not_List_A_Consumer_Twice()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        Directory.CreateDirectory(
            Path.Combine(
                _root,
                ".git"));

        var lib
            = Project("lib/Lib.csproj");

        var app
            = Project(
                "app/App.csproj",
                "../lib/Lib.csproj");

        Directory.CreateDirectory(
            Path.Combine(
                _root,
                "linked"));

        Directory.CreateSymbolicLink(
            Path.Combine(
                _root,
                "linked",
                "app"),
            Path.Combine(
                "..",
                "app"));

        var scope
            = SolutionLocator.Locate(
                [
                    Source("lib/Calc.cs"),
                ]);

        Assert.Equal(
            [
                lib,
                app,
            ],
            scope.ProjectPaths);
    }

    // A submodule has a `.git` of its own, and its other consumers are in repositories csf
    // never scans. The control: with a file of its own in the run, it is scanned.
    [Fact]
    public void A_Project_In_A_Submodule_Has_Its_Consumers_Unseen_Unless_The_Run_Is_In_It()
    {
        Directory.CreateDirectory(
            Path.Combine(
                _root,
                ".git"));

        var lib
            = Project("parts/lib/Lib.csproj");

        File.WriteAllText(
            Path.Combine(
                _root,
                "parts/.git"),
            "gitdir: ../.git/modules/parts\n");

        Project(
            "app/App.csproj",
            "../parts/lib/Lib.csproj");

        var use
            = Source("app/Use.cs");

        Assert.Equal(
            [
                lib,
            ],
            SolutionLocator.Locate(
                [
                    use,
                ])
                .WithConsumersUnseen);

        Assert.Empty(
            SolutionLocator.Locate(
                [
                    use,
                    Source("parts/lib/Calc.cs"),
                ])
                .WithConsumersUnseen);
    }

    [Fact]
    public void A_Project_Outside_The_Repository_Has_Its_Consumers_Unseen()
    {
        Directory.CreateDirectory(
            Path.Combine(
                _root,
                "repo/.git"));

        var lib
            = Project("lib/Lib.csproj");

        Project(
            "repo/app/App.csproj",
            "../../lib/Lib.csproj");

        var scope
            = SolutionLocator.Locate(
                [
                    Source("repo/app/Use.cs"),
                ]);

        Assert.Equal(
            [
                lib,
            ],
            scope.WithConsumersUnseen);
    }

    [Fact]
    public void A_Project_With_No_Path_To_The_Scope_Stays_Out()
    {
        Directory.CreateDirectory(
            Path.Combine(
                _root,
                ".git"));

        var lib
            = Project("lib/Lib.csproj");

        Project("other/Other.csproj");

        Project(
            "lib/obj/Stale/Stale.csproj",
            "../../Lib.csproj");

        Project(
            ".hidden/Hidden.csproj",
            "../lib/Lib.csproj");

        var scope
            = SolutionLocator.Locate(
                [
                    Source("lib/Calc.cs"),
                ]);

        Assert.Equal(
            [
                lib,
            ],
            scope.ProjectPaths);
    }

    [Fact]
    public void An_Outer_Solution_Listing_The_Owner_Brings_Its_Consumers()
    {
        var lib
            = Project("lib/Lib.csproj");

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
            = SolutionLocator.Locate(
                [
                    Source("lib/Calc.cs"),
                ]);

        Assert.Equal(
            Path.Combine(
                _root,
                "All.slnx"),
            scope.SolutionPath);

        Assert.Equal(
            [
                app,
                lib,
            ],
            scope
                .ProjectPaths
                .Order(StringComparer.Ordinal));
    }

    private void Solution(
        string relativePath,
        params string[] projects)
        => File.WriteAllText(
            Path.Combine(
                _root,
                relativePath),
            $"""
                <Solution>
                {string.Concat(
                projects.Select(
                    project => $"""  <Project Path="{project}" />{"\n"}"""))}</Solution>
                """);

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    [Fact]
    public void With_No_Repository_A_Project_In_One_Has_Its_Consumers_Unseen()
    {
        Directory.CreateDirectory(
            Path.Combine(
                _root,
                "shared/.git"));

        var lib
            = Project("shared/lib/Lib.csproj");

        Project(
            "scratch/App.csproj",
            "../shared/lib/Lib.csproj");

        var scope
            = SolutionLocator.Locate(
                [
                    Source("scratch/Use.cs"),
                ]);

        Assert.Equal(
            [
                lib,
            ],
            scope.WithConsumersUnseen);
    }

    private string Project(
        string relativePath,
        params string[] references)
    {
        // In the system's own separators, as the locator returns its paths.
        var path
            = Path.GetFullPath(
                relativePath,
                _root);

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                {string.Concat(
                references.Select(
                    reference => $"""    <ProjectReference Include="{reference}" />{"\n"}"""))}  </ItemGroup>
                </Project>
                """);

        return path;
    }

    private string Source(
        string relativePath)
    {
        var path
            = Path.Combine(
                _root,
                relativePath);

        File.WriteAllText(
            path,
            "class Calc { }");

        return path;
    }
}
