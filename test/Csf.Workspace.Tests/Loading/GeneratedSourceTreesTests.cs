using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

// With <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles> the SDK writes
// source-generated files under
// obj/<config>/<tfm>/generated/<generator-assembly>/<generator>/<hint>.cs. csf reads them as
// read-only semantic context so semantic rewrites of hand-written code resolve generated symbols;
// it never formats them (FileDiscovery excludes obj/, guarded in Csf.Cli.Tests.FileDiscoveryTests).
public sealed class GeneratedSourceTreesTests
{
    [Fact]
    public void Load_Adds_A_Generated_Source_Tree_So_A_Reference_To_A_Generated_Symbol_Resolves()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                analyzerPackage: "App.Generators",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);

            // The generated partial supplies `Generated.Greeter` — a symbol no
            // hand-written file declares.
            WriteGeneratedSourceFile(
                generatorAssembly: "App.Generators",
                hintName: "Greeter.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: """namespace Generated; public static class Greeter { public static string Hello() => "hi"; }""");

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """namespace App; class Program { static string M() => Generated.Greeter.Hello(); }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation;

            Assert.Contains(
                cSharpCompilation.SyntaxTrees,
                tree => tree
                    .FilePath
                    .Contains(
                        $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal));

            // The hand-written reference to the generated symbol resolves: no CS0103.
            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree => tree.FilePath == sourcePath);

            Assert.DoesNotContain(
                cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree)
                    .GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS0103");

            var invocationExpressionSyntax
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Single();

            Assert.Equal(
                "Generated.Greeter.Hello()",
                cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree)
                    .GetSymbolInfo(
                        invocationExpressionSyntax)
                    .Symbol
                    ?.ToDisplayString());
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A dual-config build leaves the same generated hint under both obj/Debug/<tfm>/generated/**
    // and obj/Release/<tfm>/generated/**. The loader must pick one config (Debug) and add the tree
    // once: adding both would re-declare Generated.Greeter (CS0101/CS0111).
    [Fact]
    public void Load_Adds_A_Generated_Tree_Once_When_Both_Debug_And_Release_Emit_The_Same_Hint()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                analyzerPackage: "App.Generators",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);

            // What `dotnet build` followed by `dotnet build -c Release` leaves behind.
            var generatedSource
                = """namespace Generated; public static class Greeter { public static string Hello() => "hi"; }""";

            WriteGeneratedSourceFile(
                config: "Debug",
                generatorAssembly: "App.Generators",
                hintName: "Greeter.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: generatedSource);

            WriteGeneratedSourceFile(
                config: "Release",
                generatorAssembly: "App.Generators",
                hintName: "Greeter.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: generatedSource);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """namespace App; class Program { static string M() => Generated.Greeter.Hello(); }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation;

            Assert.Equal(
                1,
                cSharpCompilation
                    .SyntaxTrees
                    .Count(
                        tree => tree
                            .FilePath
                            .Contains(
                                $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                                StringComparison.Ordinal)));

            Assert.DoesNotContain(
                cSharpCompilation.GetDiagnostics(),
                diagnostic => diagnostic.Id is "CS0101" or "CS0111");
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Adds_No_Generated_Trees_When_No_Generated_Directory_Exists()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            // A restored project with an obj/ but no generated/ directory: the default for a
            // project that has not opted into EmitCompilerGeneratedFiles.
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "namespace App; class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.DoesNotContain(
                loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation
                    .SyntaxTrees,
                tree => tree
                    .FilePath
                    .Contains(
                        $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Does_Not_Double_Add_The_Global_Usings_File_Sitting_Directly_Under_The_Tfm_Directory()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            // ImplicitUsings is on, so the ImplicitGlobalUsingsTree step reads the SDK's
            // GlobalUsings.g.cs, which sits directly under obj/<cfg>/<tfm>/, not under generated/.
            // The generated/ scan must not add it a second time.
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                </Project>
                """);

            var tfmObjDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "obj",
                        "Debug",
                        "net9.0"));

            var globalUsingsPath
                = Path.Combine(
                    tfmObjDirectory.FullName,
                    "App.GlobalUsings.g.cs");

            File.WriteAllText(
                globalUsingsPath,
                "global using global::System;\n");

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "namespace App; class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.Equal(
                1,
                loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation
                    .SyntaxTrees
                    .Count(
                        tree => tree.FilePath == globalUsingsPath));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // An in-repo generator is a project the consumer references: its files stay.
    [Fact]
    public void Load_Keeps_A_Generated_Tree_From_A_Referenced_Project()
    {
        var rootDirectory
            = Directory.CreateTempSubdirectory();

        try
        {
            var generatorDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "Gen"))
                    .FullName;

            var appDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "App"))
                    .FullName;

            WriteRestoredProject(
                generatorDirectory,
                "Gen",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            WriteRestoredProject(
                appDirectory,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /></ItemGroup>
                </Project>
                """);

            WriteGeneratedSourceFile(
                generatorAssembly: "Gen",
                hintName: "FromGen.g.cs",
                projectDirectory: appDirectory,
                source: """namespace Generated; public static class FromGen { }""");

            var sourcePath
                = Path.Combine(
                    appDirectory,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """namespace App; class Program { static void M() { } }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.Contains(
                loadResult
                    .Model
                    .Compilations
                    .Single(
                        projectCompilation => projectCompilation
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "App.csproj",
                                StringComparison.Ordinal))
                    .Compilation
                    .SyntaxTrees,
                tree => tree
                    .FilePath
                    .EndsWith(
                        "FromGen.g.cs",
                        StringComparison.Ordinal));
        }
        finally
        {
            rootDirectory
                .Delete(
                    recursive: true);
        }
    }

    // The reference pack ships generators of its own (System.Text.Json's among them), which no
    // package lists: their files stay for a project whose references come from that pack. The
    // test host's own pack is the one every machine that builds csf has.
    [Fact]
    public void Load_Keeps_A_Generated_Tree_From_The_Reference_Packs_Own_Generator()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """,
                targetFramework: "net11.0");

            WriteGeneratedSourceFile(
                generatorAssembly: "System.Text.Json.SourceGeneration",
                hintName: "Context.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: """namespace Generated; public static class Context { }""",
                tfm: "net11.0");

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """namespace App; class Program { static void M() { } }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.Contains(
                loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation
                    .SyntaxTrees,
                tree => tree
                    .FilePath
                    .EndsWith(
                        "Context.g.cs",
                        StringComparison.Ordinal));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A generator's folder under obj/ outlives the package that ran it. The project no longer
    // references the generator, so its files are left out: a stale declaration would bind a name
    // the build no longer has.
    [Fact]
    public void Load_Leaves_Out_A_Generated_Tree_From_A_Generator_The_Project_No_Longer_References()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            WriteGeneratedSourceFile(
                generatorAssembly: "Gone.Generators",
                hintName: "Stale.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: """namespace Generated; public static class Stale { }""");

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """namespace App; class Program { static void M() { } }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.DoesNotContain(
                loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation
                    .SyntaxTrees,
                tree => tree
                    .FilePath
                    .EndsWith(
                        "Stale.g.cs",
                        StringComparison.Ordinal));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Each per-TFM generated tree belongs only to its own TFM's compilation
    // (GeneratedSourceFileMatchesTfm matches the <tfm> path segment).
    [Fact]
    public void Load_Scopes_Each_Tfms_Generated_Tree_To_Only_That_Tfms_Compilation()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                analyzerPackage: "App.Generators",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net8.0;net9.0</TargetFrameworks>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);

            WriteGeneratedSourceFile(
                generatorAssembly: "App.Generators",
                hintName: "Net8.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: "namespace Generated; public static class Net8Marker { }",
                tfm: "net8.0");

            WriteGeneratedSourceFile(
                generatorAssembly: "App.Generators",
                hintName: "Net9.g.cs",
                projectDirectory: directoryInfo.FullName,
                source: "namespace Generated; public static class Net9Marker { }",
                tfm: "net9.0");

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "namespace App; class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            // The net8.0 compilation sees ONLY the net8.0 generated tree.
            AssertCompilationHasOnlyTfmGeneratedTree(
                expectedTfmSegment: "net8.0",
                forbiddenTfmSegment: "net9.0",
                loadResult: loadResult);

            // The net9.0 compilation sees ONLY the net9.0 generated tree.
            AssertCompilationHasOnlyTfmGeneratedTree(
                expectedTfmSegment: "net9.0",
                forbiddenTfmSegment: "net8.0",
                loadResult: loadResult);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Writes a project plus a minimal non-stale obj/project.assets.json so the loader treats it as
    // already restored.
    private static void WriteRestoredProject(
        string projectDirectory,
        string projectName,
        string projectXml,
        string? analyzerPackage = null,
        string targetFramework = "net9.0")
    {
        var projectPath
            = Path.Combine(
                projectDirectory,
                $"{projectName}.csproj");

        File.WriteAllText(
            projectPath,
            projectXml);

        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj"));

        var assetsPath
            = Path.Combine(
                directoryInfo.FullName,
                "project.assets.json");

        // An analyzer package lists its generator assembly among its files, as a restored
        // package's entry does: the loader keeps the generated files of that generator and
        // leaves out those of a generator no package, project or reference pack provides.
        var libraries
            = analyzerPackage is null
            ? "{}"
            : $$"""{ "{{analyzerPackage}}/1.0.0": { "type": "package", "path": "{{analyzerPackage.ToLowerInvariant()}}/1.0.0", "files": [ "analyzers/dotnet/cs/{{analyzerPackage}}.dll" ] } }""";

        File.WriteAllText(
            assetsPath,
            $$"""{ "targets": { "{{targetFramework}}": {} }, "libraries": {{libraries}}, "packageFolders": {} }""");

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));
    }

    // Writes a generated source file at
    // obj/<config>/<tfm>/generated/<generatorAssembly>/<generatorAssembly>/<hintName>. The doubled
    // segment mirrors the SDK's generated/<gen-asm>/<gen-type>/<hint>.cs; the loader only needs the
    // file two or more levels below <tfm>/generated/. `config` and `tfm` default to Debug/net9.0.
    private static void WriteGeneratedSourceFile(
        string generatorAssembly,
        string hintName,
        string projectDirectory,
        string source,
        string config = "Debug",
        string tfm = "net9.0")
    {
        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj",
                    config,
                    tfm,
                    "generated",
                    generatorAssembly,
                    generatorAssembly));

        File.WriteAllText(
            Path.Combine(
                directoryInfo.FullName,
                hintName),
            source);
    }

    // Asserts the per-TFM compilation named by `expectedTfmSegment` carries a generated
    // tree under its own <tfm>/generated/ path and none under `forbiddenTfmSegment`.
    private static void AssertCompilationHasOnlyTfmGeneratedTree(
        string expectedTfmSegment,
        string forbiddenTfmSegment,
        LoadResult loadResult)
    {
        var cSharpCompilation
            = loadResult
                .Model!
                .Compilations
                .Single(
                    projectCompilation => projectCompilation
                        .TargetFramework
                        .Moniker
                        == expectedTfmSegment)
                .Compilation;

        Assert.Contains(
            cSharpCompilation.SyntaxTrees,
            tree => IsGeneratedTreeForTfm(
                expectedTfmSegment,
                tree));

        Assert.DoesNotContain(
            cSharpCompilation.SyntaxTrees,
            tree => IsGeneratedTreeForTfm(
                forbiddenTfmSegment,
                tree));
    }

    // True when `tree` is a generated tree (under a generated/ directory) whose path
    // carries the given <tfm> segment.
    private static bool IsGeneratedTreeForTfm(
        string tfmSegment,
        SyntaxTree tree)
        => tree
            .FilePath
            .Contains(
                $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal)
        && tree
            .FilePath
            .Contains(
                $"{Path.DirectorySeparatorChar}{tfmSegment}{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);
}
