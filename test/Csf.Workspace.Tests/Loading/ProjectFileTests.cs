using System.IO;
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert.Equal(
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert.Equal(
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
            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                "class Kept { }");

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Dropped.cs"),
                "class Dropped { }");

            var projectPath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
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

            Assert.Contains(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                compileFiles);

            Assert.DoesNotContain(
                Path.Combine(
                    directoryInfo
                        .FullName,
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
            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                "class Kept { }");

            var fixtureDir
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo
                            .FullName,
                        "Fixtures",
                        "Case1"));

            var fixtureFile
                = Path.Combine(
                    fixtureDir
                        .FullName,
                    "input.cs");

            File.WriteAllText(
                fixtureFile,
                "class A { }");

            var projectPath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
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

            Assert.Contains(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                compileFiles);

            Assert.DoesNotContain(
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
            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Ignored.cs"),
                "class Ignored { }");

            var projectPath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                  </PropertyGroup>
                </Project>
                """);

            Assert.Empty(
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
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
                = ProjectFile.Parse(
                    projectPath);

            Assert.Equal(
                [
                    "ALWAYS",
                    "LEGACY"
                ],
                projectFile
                    .DefineConstantsFor(
                        new TargetFramework(
                            "net8.0")));

            Assert.Equal(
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert.Equal(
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework>{propertyGroupBody}</PropertyGroup>
                </Project>
                """);

            Assert.Equal(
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
    public void Parse_Reads_Multiple_TargetFrameworks_And_ProjectReferences()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "Lib.csproj");

            File.WriteAllText(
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
                = ProjectFile.Parse(
                    projectPath);

            Assert.Equal(
                [
                    new TargetFramework(
                        "net8.0"),
                    new TargetFramework(
                        "net9.0")
                ],
                projectFile
                    .TargetFrameworks);

            var expectedReference
                = Path.GetFullPath(
                    Path.Combine(
                        directoryInfo
                            .FullName,
                        "..",
                        "Other",
                        "Other.csproj"));

            Assert.Equal(
                [
                    expectedReference
                ],
                projectFile
                    .ProjectReferencePaths);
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <DefineConstants>DEBUG;CUSTOM</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Program.cs"),
                "class Program { }");

            Directory.CreateDirectory(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj"));

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj",
                    "Generated.cs"),
                "class Generated { }");

            var projectFile
                = ProjectFile.Parse(
                    projectPath);

            Assert.Equal(
                [
                    new TargetFramework(
                        "net9.0")
                ],
                projectFile
                    .TargetFrameworks);

            Assert.Equal(
                [
                    "DEBUG",
                    "CUSTOM"
                ],
                projectFile
                    .DefineConstants);

            Assert.Contains(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Program.cs"),
                projectFile
                    .CompileFiles);

            Assert.DoesNotContain(
                projectFile
                    .CompileFiles,
                file => file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
