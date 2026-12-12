using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectFileTests
{
    [Theory]
    [InlineData(
        "<TargetFramework>net9.0</TargetFramework>",
        true)]
    [InlineData(
        "<TargetFramework>net6.0</TargetFramework>",
        true)]
    [InlineData(
        "<TargetFramework>net5.0</TargetFramework>",
        false)]
    [InlineData(
        "<TargetFramework>netstandard2.0</TargetFramework>",
        false)]
    [InlineData(
        "<TargetFramework>net472</TargetFramework>",
        false)]
    // A multi-target library that also targets an old framework: the minimum
    // (netstandard2.0 → C# 7.3) wins, so file-scoped namespaces are unsafe.
    [InlineData(
        "<TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>",
        false)]
    // An explicit LangVersion overrides the TFM default in either direction.
    [InlineData(
        "<TargetFramework>netstandard2.0</TargetFramework><LangVersion>10</LangVersion>",
        true)]
    [InlineData(
        """<TargetFramework>netstandard2.0</TargetFramework><LangVersion>latest</LangVersion>""",
        true)]
    [InlineData(
        "<TargetFramework>net9.0</TargetFramework><LangVersion>7.3</LangVersion>",
        false)]
    // <LangVersion>default</LangVersion> is the TFM's default version, NOT "latest":
    // netstandard2.0 stays C# 7.3, net9.0 is C# 10+.
    [InlineData(
        """<TargetFramework>netstandard2.0</TargetFramework><LangVersion>default</LangVersion>""",
        false)]
    [InlineData(
        "<TargetFramework>net9.0</TargetFramework><LangVersion>default</LangVersion>",
        true)]
    public void AllowsFileScopedNamespaces_Honours_LangVersion_And_Tfm(
        string propertyGroupBody,
        bool expected)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert
                .Equal(
                    expected,
                    ProjectFile
                        .Parse(
                            projectPath)
                        .EffectiveCSharpVersion
                        .Allows(
                            LanguageFeature.FileScopedNamespaces));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Theory]
    // Newlines inside non-verbatim interpolation holes are a C# 11 feature, so the
    // gate opens at net7.0 (C# 11) and stays shut for net6.0 (C# 10) and below.
    [InlineData(
        "<TargetFramework>net9.0</TargetFramework>",
        true)]
    [InlineData(
        "<TargetFramework>net7.0</TargetFramework>",
        true)]
    [InlineData(
        "<TargetFramework>net6.0</TargetFramework>",
        false)]
    [InlineData(
        "<TargetFramework>netstandard2.0</TargetFramework>",
        false)]
    // The minimum target wins for a multi-target library.
    [InlineData(
        "<TargetFrameworks>net9.0;net6.0</TargetFrameworks>",
        false)]
    // An explicit LangVersion overrides the TFM default in either direction.
    [InlineData(
        "<TargetFramework>net6.0</TargetFramework><LangVersion>11</LangVersion>",
        true)]
    [InlineData(
        "<TargetFramework>net9.0</TargetFramework><LangVersion>10</LangVersion>",
        false)]
    public void AllowsNewlinesInInterpolations_Honours_LangVersion_And_Tfm(
        string propertyGroupBody,
        bool expected)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert
                .Equal(
                    expected,
                    ProjectFile
                        .Parse(
                            projectPath)
                        .EffectiveCSharpVersion
                        .Allows(
                            LanguageFeature.NewlinesInInterpolations));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void CompileFiles_Honours_Compile_Remove()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Kept.cs"),
                    "class Kept { }");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Dropped.cs"),
                    "class Dropped { }");

            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><Compile Remove="Dropped.cs" /></ItemGroup>
                </Project>
                """);

            var compileFiles
                = ProjectFile
                    .Parse(
                        projectPath)
                    .CompileFiles;

            Assert
                .Contains(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Kept.cs"),
                    compileFiles);

            Assert
                .DoesNotContain(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Dropped.cs"),
                    compileFiles);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void CompileFiles_Honours_Compile_Remove_Glob()
    {
        // A globbed `<Compile Remove="Fixtures\**\*.cs" />` (the shape the GoldenTests
        // project uses for its Cases fixtures) must exclude every matching file, not be
        // treated as one literal path that matches nothing. Otherwise the test fixtures
        // land in the compilation and the reorder pre-pass tries to rewrite them.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Kept.cs"),
                    "class Kept { }");

            var fixtureDir
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "Fixtures",
                                "Case1"));

            var fixtureFile
                = Path
                    .Combine(
                        fixtureDir.FullName,
                        "input.cs");

            File
                .WriteAllText(
                    fixtureFile,
                    "class A { }");

            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><Compile Remove="Fixtures\**\*.cs" /></ItemGroup>
                </Project>
                """);

            var compileFiles
                = ProjectFile
                    .Parse(
                        projectPath)
                    .CompileFiles;

            Assert
                .Contains(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Kept.cs"),
                    compileFiles);

            Assert
                .DoesNotContain(
                    fixtureFile,
                    compileFiles);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void CompileFiles_Is_Empty_When_Default_Compile_Items_Are_Disabled()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Ignored.cs"),
                    "class Ignored { }");

            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                  </PropertyGroup>
                </Project>
                """);

            Assert
                .Empty(
                    ProjectFile
                        .Parse(
                            projectPath)
                        .CompileFiles);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void DefineConstantsFor_Excludes_Constants_From_A_Non_Matching_Tfm_Condition()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net8.0;net9.0</TargetFrameworks>
                    <DefineConstants>ALWAYS</DefineConstants>
                  </PropertyGroup>
                  <PropertyGroup Condition="'$(TargetFramework)' == 'net8.0'">
                    <DefineConstants>$(DefineConstants);LEGACY</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            Assert
                .Equal(
                    [
                        "ALWAYS",
                        "LEGACY"
                    ],
                    projectFile
                        .DefineConstantsFor(
                            new TargetFramework(
                                "net8.0")));

            Assert
                .Equal(
                    [
                        "ALWAYS"
                    ],
                    projectFile
                        .DefineConstantsFor(
                            new TargetFramework(
                                "net9.0")));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Theory]
    [InlineData(
        "<ImplicitUsings>enable</ImplicitUsings>",
        true)]
    [InlineData(
        "<ImplicitUsings>true</ImplicitUsings>",
        true)]
    // MSBuild compares property values case-insensitively.
    [InlineData(
        "<ImplicitUsings>Enable</ImplicitUsings>",
        true)]
    [InlineData(
        "<ImplicitUsings>disable</ImplicitUsings>",
        false)]
    [InlineData(
        "<ImplicitUsings>false</ImplicitUsings>",
        false)]
    [InlineData(
        "",
        false)]
    public void ImplicitUsingsEnabled_Honours_The_Property(
        string propertyGroupBody,
        bool expected)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert
                .Equal(
                    expected,
                    ProjectFile
                        .Parse(
                            projectPath)
                        .ImplicitUsingsEnabled);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Theory]
    [InlineData(
        "<Nullable>enable</Nullable>",
        NullableContextOptions.Enable)]
    [InlineData(
        "<Nullable>disable</Nullable>",
        NullableContextOptions.Disable)]
    [InlineData(
        "<Nullable>annotations</Nullable>",
        NullableContextOptions.Annotations)]
    [InlineData(
        "<Nullable>warnings</Nullable>",
        NullableContextOptions.Warnings)]
    // MSBuild compares property values case-insensitively.
    [InlineData(
        "<Nullable>Enable</Nullable>",
        NullableContextOptions.Enable)]
    // An absent <Nullable> leaves the project nullable-oblivious (the SDK default
    // for a project that does not opt in).
    [InlineData(
        "",
        NullableContextOptions.Disable)]
    // An unrecognized value falls back to disabled, keeping the formatter conservative.
    [InlineData(
        "<Nullable>bogus</Nullable>",
        NullableContextOptions.Disable)]
    public void NullableContextOptions_Honours_The_Property(
        string propertyGroupBody,
        NullableContextOptions expected)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert
                .Equal(
                    expected,
                    ProjectFile
                        .Parse(
                            projectPath)
                        .NullableContextOptions);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_PrivateAssets_Is_Case_Insensitive()
    {
        // "All", "all", "ALL", "aLL" all mean the same thing.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Consumer.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Lower\Lower.csproj" PrivateAssets="all" />
                    <ProjectReference Include="..\Upper\Upper.csproj" PrivateAssets="ALL" />
                    <ProjectReference Include="..\Mixed\Mixed.csproj" PrivateAssets="aLL" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            Assert
                .All(
                    projectFile.ProjectReferences,
                    entry => Assert.True(entry.PrivateAssetsAll));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_Multiple_TargetFrameworks_And_ProjectReferences()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Lib.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net8.0;net9.0</TargetFrameworks>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Other\Other.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            Assert
                .Equal(
                    [
                        new TargetFramework(
                            "net8.0"),
                        new TargetFramework(
                            "net9.0")
                    ],
                    projectFile.TargetFrameworks);

            var expectedReference
                = Path
                    .GetFullPath(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "..",
                                "Other",
                                "Other.csproj"));

            Assert
                .Equal(
                    [
                        expectedReference
                    ],
                    projectFile.ProjectReferencePaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_PrivateAssets_All_From_Attribute()
    {
        // PrivateAssets="All" (case-insensitive) as an XML attribute on a
        // ProjectReference must surface as ProjectReferenceEntry.PrivateAssetsAll = true.
        // ProjectLoader's transitive walk then skips that edge's onward closure.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Consumer.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Private\Private.csproj" PrivateAssets="All" />
                    <ProjectReference Include="..\Public\Public.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            Assert
                .Equal(
                    2,
                    projectFile
                        .ProjectReferences
                        .Count);

            var privateEntry
                = projectFile
                    .ProjectReferences
                    .Single(
                        entry =>
                            entry
                                .Path
                                .Contains(
                                    "Private"));

            Assert
                .True(
                    privateEntry.PrivateAssetsAll);

            var publicEntry
                = projectFile
                    .ProjectReferences
                    .Single(
                        entry =>
                            entry
                                .Path
                                .Contains(
                                    "Public"));

            Assert
                .False(
                    publicEntry.PrivateAssetsAll);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_PrivateAssets_All_From_Child_Element()
    {
        // PrivateAssets is also valid as a nested XML element (the MSBuild form most
        // tooling emits when configured via the IDE). Both forms must parse the same.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Consumer.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Private\Private.csproj">
                      <PrivateAssets>All</PrivateAssets>
                    </ProjectReference>
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            var projectReferenceEntry
                = Assert
                    .Single(
                        projectFile.ProjectReferences);

            Assert
                .True(
                    projectReferenceEntry.PrivateAssetsAll);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_PrivateAssets_With_Partial_Value_As_Not_All()
    {
        // Only "All" (case-insensitive) suppresses the transitive closure. Other
        // values — `compile`, `runtime`, an empty string — are valid MSBuild but
        // don't mean "block everything", so csf keeps the edge in the transitive
        // walk. Conservative: under-modelling is fine; over-blocking would drop
        // genuine references and break compilation.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Consumer.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Other\Other.csproj" PrivateAssets="compile" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            var projectReferenceEntry
                = Assert
                    .Single(
                        projectFile.ProjectReferences);

            Assert
                .False(
                    projectReferenceEntry.PrivateAssetsAll);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_ReferenceOutputAssembly_False()
    {
        // ReferenceOutputAssembly="false" (the analyzer / build-only reference shape, here also
        // carrying OutputItemType="Analyzer") must surface as ReferenceOutputAssembly = false; a
        // plain reference defaults true. ProjectLoader then skips the analyzer edge as a compile
        // reference, so it never degrades the referrer.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Consumer.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Analyzers\Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                    <ProjectReference Include="..\Lib\Lib.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            var analyzerEntry
                = projectFile
                    .ProjectReferences
                    .Single(
                        entry =>
                            entry
                                .Path
                                .Contains(
                                    "Analyzers"));

            Assert
                .False(
                    analyzerEntry.ReferenceOutputAssembly);

            var libEntry
                = projectFile
                    .ProjectReferences
                    .Single(
                        entry =>
                            entry
                                .Path
                                .Contains(
                                    "Lib"));

            Assert
                .True(
                    libEntry.ReferenceOutputAssembly);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_Single_TargetFramework_And_DefaultCompileItems()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <DefineConstants>DEBUG;CUSTOM</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Program.cs"),
                    "class Program { }");

            Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "obj"));

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "obj",
                            "Generated.cs"),
                    "class Generated { }");

            var projectFile
                = ProjectFile
                    .Parse(
                        projectPath);

            Assert
                .Equal(
                    [
                        new TargetFramework(
                            "net9.0")
                    ],
                    projectFile.TargetFrameworks);

            Assert
                .Equal(
                    [
                        "DEBUG",
                        "CUSTOM"
                    ],
                    projectFile.DefineConstants);

            Assert
                .Contains(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Program.cs"),
                    projectFile.CompileFiles);

            Assert
                .DoesNotContain(
                    projectFile.CompileFiles,
                    file =>
                        file
                            .Contains(
                                $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A `<TargetFrameworks>` value that is an UNEXPANDED MSBuild property reference —
    // `$(LibraryFrameworks)` — is NOT a real target framework. csf's shallow .csproj parse
    // ignores conditions, so a project that selects its TFM set with two condition-guarded
    // elements (Newtonsoft.Json's exact shape: `Condition="'$(LibraryFrameworks)'==''"` for
    // the real list, `Condition="'$(LibraryFrameworks)'!=''"` for `$(LibraryFrameworks)`)
    // would otherwise manufacture a PHANTOM `$(LibraryFrameworks)` TargetFramework the real
    // build never produces. Because `$` sorts before every letter, that phantom compilation
    // becomes Compilations[0] — the one SemanticModelProvider binds every file against — and
    // its empty DefineConstants flip `#if`-guarded polyfills on, diverging the semantic model
    // (CS8019) from every real TFM and driving unused_using to delete a needed using (#237).
    // `$(...)`-valued tokens must be dropped, exactly as DefineConstants already drops them.
    [Fact]
    public void TargetFrameworks_Drops_Unexpanded_MSBuild_Property_References()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks Condition="'$(LibraryFrameworks)'==''">net8.0;net6.0;netstandard2.0</TargetFrameworks>
                    <TargetFrameworks Condition="'$(LibraryFrameworks)'!=''">$(LibraryFrameworks)</TargetFrameworks>
                  </PropertyGroup>
                </Project>
                """);

            var monikers
                = ProjectFile
                    .Parse(
                        projectPath)
                    .TargetFrameworks
                    .Select(targetFramework => targetFramework.Moniker)
                    .ToList();

            Assert
                .DoesNotContain(
                    "$(LibraryFrameworks)",
                    monikers);

            Assert
                .Equal(
                    [
                        "net6.0",
                        "net8.0",
                        "netstandard2.0",
                    ],
                    monikers
                        .OrderBy(
                            moniker => moniker,
                            System
                                .StringComparer
                                .Ordinal));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
