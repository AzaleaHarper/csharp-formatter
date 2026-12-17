using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderTests
{
    [Fact]
    public void ExternalProjectReferenceAssembly_Finds_The_Build_Output_Dll_For_A_Tfm()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Lib.csproj");

            File.WriteAllText(
                projectPath,
                "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            // A typical SDK build output layout: bin/<Config>/<TFM>/<AssemblyName>.dll.
            var outputDir
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "bin",
                        "Debug",
                        "net9.0"));

            var dllPath
                = Path.Combine(
                    outputDir.FullName,
                    "Lib.dll");

            File.WriteAllBytes(
                dllPath,
                []);

            var resolved
                = ProjectLoader.ExternalProjectReferenceAssembly(
                    projectPath,
                    new TargetFramework(
                        "net9.0"));

            Assert.Equal(
                Path.GetFullPath(
                    dllPath),
                resolved);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ExternalProjectReferenceAssembly_Is_Null_When_No_Build_Output_Exists()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Lib.csproj");

            File.WriteAllText(
                projectPath,
                "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            Assert.Null(
                ProjectLoader.ExternalProjectReferenceAssembly(
                    projectPath,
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

    [Fact]
    public void Load_Binds_A_Project_At_Its_Own_Language_Version()
    {
        // net9.0 compiles at C# 13 by default. Roslyn's own default is its newest version, under
        // which `field` in an accessor is the property's backing field; bound at C# 13, as the
        // compiler builds it, the getter reads the class's field named `field`.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Holder.cs");

            File.WriteAllText(
                sourcePath,
                "class Holder { private long field = 7; public long P { get => field; } }");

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

            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree => tree.FilePath == sourcePath);

            Assert.Equal(
                Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp13,
                ((Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)syntaxTree.Options).LanguageVersion);

            var read
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ArrowExpressionClauseSyntax>()
                    .Single()
                    .Expression;

            Assert.Equal(
                "Holder.field",
                cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree)
                    .GetSymbolInfo(
                        read)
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

    [Fact]
    public void Load_Builds_A_Nullable_Aware_Compilation_When_Nullable_Is_Enabled()
    {
        // The project opts into nullable reference types, so the compilation must too: otherwise
        // the SemanticModel reports every annotation as None, and the semantic cleanup rewriters
        // (RedundantCast, VarVsExplicit) read these annotations.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                """class C { string M(string? s) => s ?? ""; string N(string x) => x; }""");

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

            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree => tree.FilePath == sourcePath);

            var parameters
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax>()
                    .Select(
                        parameter => (IParameterSymbol)cSharpCompilation
                            .GetSemanticModel(
                                syntaxTree)
                            .GetDeclaredSymbol(
                                parameter)!)
                    .ToList();

            Assert.Equal(
                NullableAnnotation.Annotated,
                parameters
                    .Single(
                        parameter => parameter.Name == "s")
                    .NullableAnnotation);

            Assert.Equal(
                NullableAnnotation.NotAnnotated,
                parameters
                    .Single(
                        parameter => parameter.Name == "x")
                    .NullableAnnotation);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Builds_One_Compilation_Per_Project_With_In_Set_References_Resolved()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Lib"));

            var appDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "App"));

            WriteRestoredProject(
                libDirectory.FullName,
                "Lib",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    libDirectory.FullName,
                    "Widget.cs"),
                "namespace Lib; public class Widget { }");

            WriteRestoredProject(
                appDirectory.FullName,
                "App",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path.Combine(
                    libDirectory.FullName,
                    "Lib.csproj")}" /></ItemGroup>
                </Project>
                """);

            var appSource
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                appSource,
                "class Program { static void Main() { _ = new Lib.Widget(); } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        appSource,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            // One compilation per project: App's and Lib's.
            Assert.Equal(
                2,
                loadResult
                    .Model
                    .Compilations
                    .Count);

            // Lib.Widget is resolvable from App's compilation via the in-set
            // CompilationReference the loader installs.
            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single(
                        projectCompilation => projectCompilation
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "App.csproj",
                                StringComparison.Ordinal))
                    .Compilation;

            var iNamedTypeSymbol
                = cSharpCompilation
                    .GetTypeByMetadataName(
                        "Lib.Widget");

            Assert.NotNull(
                iNamedTypeSymbol);

            Assert.NotEqual(
                TypeKind.Error,
                iNamedTypeSymbol.TypeKind);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Builds_One_Compilation_Per_Tfm_When_Assets_Are_Present()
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

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var workspaceModel
                = loadResult.Model;

            Assert.Equal(
                [
                    new TargetFramework(
                        "net9.0"),
                ],
                workspaceModel
                    .Compilations
                    .Select(
                        compilation => compilation.TargetFramework));

            Assert.Equal(
                [
                    sourcePath,
                ],
                workspaceModel.FormattingScope);

            Assert.Contains(
                sourcePath,
                workspaceModel.Universe);

            Assert.Single(
                workspaceModel
                    .Compilations[0]
                    .Compilation
                    .SyntaxTrees);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Degrades_The_Referrer_When_A_ProjectReference_Points_Outside_The_Loaded_Set()
    {
        // A ProjectReference to a .csproj missing on disk must not abort the run. App restores and
        // parses, so it gets a compilation and the model is published, but the dangling reference
        // resolves to nothing, so App is Degraded. (SolutionLocator's File.Exists guard keeps
        // Missing.csproj out of the loaded set, so it shows only as an unresolved out-of-set edge.)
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
                  <ItemGroup><ProjectReference Include="Missing\Missing.csproj" /></ItemGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var projectLoadOutcome
                = loadResult
                    .Model
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "App.csproj",
                                StringComparison.Ordinal));

            Assert.Equal(
                ProjectSoundness.Degraded,
                projectLoadOutcome.Soundness);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Fails_A_Project_With_No_Usable_Restore_Output_But_Keeps_A_Sound_Sibling()
    {
        // A project whose restore output is unreadable is Failed (no compilation, but still in
        // Outcomes so version gates can read its C# version); its independent sibling stays Sound
        // and the model is published.
        //
        // Broken's assets file is corrupt but fresh on purpose: present and newer than its .csproj,
        // so no restore fires and it is not stale, yet AssetsFile.Parse throws. That gives a
        // deterministic Failed that does not depend on how `dotnet restore` treats a bad package on
        // this machine.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var soundDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Sound"));

            var brokenDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Broken"));

            WriteRestoredProject(
                soundDirectory.FullName,
                "Sound",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            var soundSource
                = Path.Combine(
                    soundDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                soundSource,
                "class Program { static void Main() { } }");

            var brokenSource
                = WriteProjectWithCorruptAssets(
                    brokenDirectory.FullName);

            var loadResult
                = ProjectLoader.Load(
                    [
                        brokenSource,
                        soundSource,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            Assert.Equal(
                ProjectSoundness.Failed,
                OutcomeFor(
                    loadResult.Model,
                    "Broken.csproj")
                    .Soundness);

            Assert.Equal(
                ProjectSoundness.Sound,
                OutcomeFor(
                    loadResult.Model,
                    "Sound.csproj")
                    .Soundness);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Writes a parseable Broken.csproj plus a corrupt but fresh obj/project.assets.json, so the
    // loader reads it without a restore and AssetsFile.Parse throws. Returns its .cs source path.
    private static string WriteProjectWithCorruptAssets(
        string projectDirectory)
    {
        var projectPath
            = Path.Combine(
                projectDirectory,
                "Broken.csproj");

        File.WriteAllText(
            projectPath,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj"));

        var assetsPath
            = Path.Combine(
                directoryInfo.FullName,
                "project.assets.json");

        File.WriteAllText(
            assetsPath,
            "{ this is not valid json");

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));

        var sourcePath
            = Path.Combine(
                projectDirectory,
                "Broken.cs");

        File.WriteAllText(
            sourcePath,
            "class Broken { }");

        return sourcePath;
    }

    private static ProjectLoadOutcome OutcomeFor(
        WorkspaceModel model,
        string projectFileName)
        => model
            .Outcomes
            .Single(
                outcome => outcome
                    .Project
                    .ProjectFilePath
                    .EndsWith(
                        projectFileName,
                        StringComparison.Ordinal));

    [Fact]
    public void Load_Isolates_Global_Using_Directives_Per_Project()
    {
        // Each project gets its own compilation, so a `global using X = Foo` in one project must
        // not be visible from another at the same TFM; if it were, the whole-set parameter reorder
        // would bind a bare `X` at a call site to the foreign alias's target and corrupt
        // cross-project rewrites.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Lib"));

            var sidecarDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Sidecar"));

            // Lib defines its own Widget type and a Program that names it bare.
            WriteRestoredProject(
                libDirectory.FullName,
                "Lib",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    libDirectory.FullName,
                    "Widget.cs"),
                "namespace Lib; public class Widget { }");

            var libProgramSource
                = Path.Combine(
                    libDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                libProgramSource,
                "namespace Lib; class Program { static void M() { _ = new Widget(); } }");

            // Sidecar is a peer project Lib does not reference; its global using aliases the bare
            // name `Widget` to a foreign type.
            WriteRestoredProject(
                sidecarDirectory.FullName,
                "Sidecar",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    sidecarDirectory.FullName,
                    "GlobalUsings.cs"),
                "global using Widget = System.String;");

            var loadResult
                = ProjectLoader.Load(
                    [
                        libProgramSource,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single(
                        projectCompilation => projectCompilation
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "Lib.csproj",
                                StringComparison.Ordinal))
                    .Compilation;

            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree => tree.FilePath == libProgramSource);

            var objectCreationExpressionSyntax
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax>()
                    .Single();

            var typeInfo
                = cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree)
                    .GetTypeInfo(
                        objectCreationExpressionSyntax);

            // The bare `Widget` must bind to Lib.Widget, not to Sidecar's alias target
            // System.String.
            Assert.Equal(
                "Lib.Widget",
                typeInfo.Type?.ToDisplayString());
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Shaped like Newtonsoft.Json: two condition-guarded <TargetFrameworks> elements whose
    // complementary branch holds a bare `$(...)` property, plus a `#if !HAVE_DIAG` polyfill that
    // shadows a BCL type when the define is absent; the consumer uses the BCL type in active code.
    // A phantom `$(LibraryFrameworks)` compilation would sort first (`$` sorts before letters) and,
    // lacking HAVE_DIAG, bind `TraceLevel` to the polyfill: `using System.Diagnostics;` would then
    // look unnecessary (CS8019) and be deleted, breaking the real net8.0 build.
    [Fact]
    public void Load_Multi_Tfm_With_Conditional_Property_Tfms_Does_Not_Flag_A_Using_A_Real_Tfm_Needs()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteMultiTfmRestoredProject(
                directoryInfo.FullName);

            // The polyfill: under any TFM WITHOUT HAVE_DIAG, `App.TraceLevel` exists and
            // shadows the BCL type for an unqualified `TraceLevel`. net8.0 defines HAVE_DIAG,
            // so the polyfill is disabled there and `TraceLevel` is the BCL one.
            File.WriteAllText(
                Path.Combine(
                    directoryInfo.FullName,
                    "TraceLevel.cs"),
                """
                #if !HAVE_DIAG
                namespace App
                {
                    public enum TraceLevel { Off = 0, }
                }
                #endif
                """);

            // The consumer: NO #if. Uses System.Diagnostics.TraceLevel in active code, so
            // `using System.Diagnostics;` is genuinely needed under net8.0.
            var consumerPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Consumer.cs");

            File.WriteAllText(
                consumerPath,
                """
                using System.Diagnostics;
                namespace App
                {
                    public interface IConsumer
                    {
                        TraceLevel Level { get; }
                    }
                }
                """);

            var loadResult
                = ProjectLoader.Load(
                    [
                        consumerPath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var containing
                = loadResult
                    .Model
                    .ProjectCompilationsContaining(
                        consumerPath);

            Assert.DoesNotContain(
                containing,
                projectCompilation => projectCompilation
                    .TargetFramework
                    .Moniker
                    .StartsWith(
                        '$'));

            // SemanticModelProvider binds every file against Compilations[0] (ordinal-first
            // moniker). Reproduce that pick and assert the binding the rewriter would see.
            var pickedCompilation
                = containing[0];

            Assert.False(
                pickedCompilation
                    .TargetFramework
                    .Moniker
                    .StartsWith(
                        '$'));

            var syntaxTree
                = pickedCompilation
                    .SyntaxTreeFor(
                        consumerPath)!;

            var semanticModel
                = pickedCompilation
                    .Compilation
                    .GetSemanticModel(
                        syntaxTree);

            var identifierNameSyntax
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax>()
                    .First(
                        identifierName => identifierName
                            .Identifier
                            .Text
                            == "TraceLevel");

            var iSymbol
                = semanticModel
                    .GetSymbolInfo(
                        identifierNameSyntax)
                    .Symbol;

            // The using is needed: TraceLevel binds to the BCL System.Diagnostics type, NOT
            // the local App.TraceLevel polyfill, so no CS8019 fires on the using.
            Assert.Equal(
                "System.Diagnostics",
                iSymbol
                    ?.ContainingNamespace
                    ?.ToString());

            Assert.DoesNotContain(
                semanticModel.GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS8019");
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Two condition-guarded <TargetFrameworks> (the real list and the bare `$(LibraryFrameworks)`
    // complement) and a <DefineConstants> that adds HAVE_DIAG only under net8.0. The net8.0 assets
    // file is not stale, so no restore runs.
    private static void WriteMultiTfmRestoredProject(
        string projectDirectory)
    {
        var projectPath
            = Path.Combine(
                projectDirectory,
                "App.csproj");

        File.WriteAllText(
            projectPath,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks Condition="'$(LibraryFrameworks)'==''">net8.0</TargetFrameworks>
                <TargetFrameworks Condition="'$(LibraryFrameworks)'!=''">$(LibraryFrameworks)</TargetFrameworks>
              </PropertyGroup>
              <PropertyGroup Condition="'$(TargetFramework)'=='net8.0'">
                <DefineConstants>HAVE_DIAG</DefineConstants>
              </PropertyGroup>
            </Project>
            """);

        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj"));

        var assetsPath
            = Path.Combine(
                directoryInfo.FullName,
                "project.assets.json");

        File.WriteAllText(
            assetsPath,
            """{ "targets": { "net8.0": {} }, "libraries": {}, "packageFolders": {} }""");

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));
    }

    // net20: all-numeric; an ordinal sort puts it (net20 < net9.0) at [0].
    // net48: must not be read as version 48 and sorted above net9.0. The NetVersion regex
    //   requires a dot (net{N}.{M}), so net48 parses to null and ranks below every netX.0; a regex
    //   that dropped the dot would break this silently without the row.
    // netstandard2.0: netstandard must rank below netX.0, though "netstandard2.0" sorts after
    //   "net9.0" only by coincidence of letters.
    [Theory]
    [InlineData("net20;net9.0")]
    [InlineData("net48;net9.0")]
    [InlineData("netstandard2.0;net9.0")]
    public void Load_Orders_The_Newest_Resolvable_Tfm_First_For_A_Multi_Tfm_Project(
        string targetFrameworks)
    {
        // SemanticModelProvider binds every file against Compilations[0], so for a multi-TFM
        // project the newest resolvable TFM (the highest net{N}.{M}, which gets a real ref pack)
        // must come first, not the alphabetically first moniker, which may resolve only via the TPA
        // fallback. Monikers with no parseable NetVersion (net48, netstandard2.0, net20) rank last.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName,
                "App",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFrameworks>{targetFrameworks}</TargetFrameworks></PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var workspaceModel
                = loadResult.Model;

            Assert.Equal(
                2,
                workspaceModel
                    .Compilations
                    .Count);

            // Compilations[0], the one SemanticModelProvider binds every file against.
            Assert.Equal(
                new TargetFramework(
                    "net9.0"),
                workspaceModel
                    .Compilations[0]
                    .TargetFramework);

            // And ProjectCompilationsContaining (which preserves Compilations order, so
            // [0] is what TryWorkspaceModel takes) agrees for the file itself.
            Assert.Equal(
                new TargetFramework(
                    "net9.0"),
                workspaceModel
                    .ProjectCompilationsContaining(
                        sourcePath)[0]
                    .TargetFramework);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Prefers_The_Annotated_Shared_Framework_Ref_Pack_Over_A_NuGet_Facade()
    {
        // A non-`.Web` project lists only Microsoft.NETCore.App under frameworkReferences, so an
        // ASP.NET Core type arrives transitively as the package Microsoft.AspNetCore.Http.Features
        // 2.3.0, a netstandard2.0 facade with no NullableAttribute: bound from it,
        // ISession.TryGetValue's `out byte[] value` reads as None. `dotnet build` resolves that
        // assembly from the annotated Microsoft.AspNetCore.App shared framework (`out byte[]?`), so
        // the loader swaps the facade for the installed ref-pack DLL; the semantic cleanup
        // rewriters depend on matching the build. Needs a real restore (so the facade lands in
        // assets) under /var/tmp, and skips if the AspNetCore.App ref-pack is not installed.
        if (!IsAspNetCoreHttpFeaturesRefPackIsInstalled())
        {
            return;
        }

        var directoryInfo
            = CreateVarTmpSubdirectory();

        try
        {
            var appDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "App"));

            File.WriteAllText(
                Path.Combine(
                    appDirectory.FullName,
                    "App.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.AspNetCore.Http.Features" Version="2.3.0" />
                  </ItemGroup>
                </Project>
                """);

            var sourcePath
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            // ISession lives in namespace Microsoft.AspNetCore.Http (NOT .Http.Features,
            // despite shipping in the Http.Features assembly), in both the facade and the
            // ref-pack.
            File.WriteAllText(
                sourcePath,
                """
                using Microsoft.AspNetCore.Http;
                class C { void M(ISession session) { session.TryGetValue("k", out var v); } }
                """);

            Assert.True(
                RestoreUnderVarTmp(
                    appDirectory.FullName),
                "dotnet restore failed for the facade-package test project");

            var iParameterSymbol
                = TryGetValueOutParameter(
                    sourcePath);

            // Annotated, as the ref-pack declares, not the facade's None.
            Assert.Equal(
                NullableAnnotation.Annotated,
                iParameterSymbol.NullableAnnotation);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // The swap can only fire when the Microsoft.AspNetCore.App ref-pack is installed for net9.0, so
    // the test skips without it rather than failing on a machine with no ASP.NET Core targeting
    // pack.
    private static bool IsAspNetCoreHttpFeaturesRefPackIsInstalled()
        => FrameworkReferences.SharedFrameworkAssembliesByName(
            new TargetFramework(
                "net9.0"))
            .ContainsKey(
                "Microsoft.AspNetCore.Http.Features");

    // A temp directory under /var/tmp (the main drive), NOT Directory.CreateTempSubdirectory's
    // /tmp — a small tmpfs that a real `dotnet restore` (obj/, NuGet assets) can fill.
    private static DirectoryInfo CreateVarTmpSubdirectory()
        => Directory.CreateDirectory(
            Path.Combine(
                "/var/tmp",
                $"csf-refpack-{Path.GetRandomFileName()}"));

    // Restores <paramref name="projectDirectory"/> with TMPDIR forced to /var/tmp so the
    // restore's scratch space also stays off the /tmp tmpfs. Returns the restore's success.
    private static bool RestoreUnderVarTmp(
        string projectDirectory)
    {
        System.Diagnostics.ProcessStartInfo processStartInfo
            = new(
                "dotnet",
                "restore")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                WorkingDirectory = projectDirectory,
            };

        processStartInfo.Environment["TMPDIR"]
            = "/var/tmp";

        using var process
            = System.Diagnostics.Process.Start(
                processStartInfo)!;

        process.WaitForExit();

        return process.ExitCode == 0;
    }

    // Loads the project owning <paramref name="sourcePath"/> and returns the `out` parameter of its
    // ISession.TryGetValue(string, out byte[]) call, whose annotation tells the oblivious facade
    // (None) from the annotated ref-pack (Annotated).
    private static IParameterSymbol TryGetValueOutParameter(
        string sourcePath)
    {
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

        var syntaxTree
            = cSharpCompilation
                .SyntaxTrees
                .Single(
                    tree => tree.FilePath == sourcePath);

        var invocationExpressionSyntax
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
                .Single();

        var iMethodSymbol
            = (IMethodSymbol)cSharpCompilation
                .GetSemanticModel(
                    syntaxTree)
                .GetSymbolInfo(
                    invocationExpressionSyntax)
                .Symbol!;

        return iMethodSymbol
            .Parameters
            .Single(
                parameter => parameter.RefKind == RefKind.Out);
    }

    [Fact]
    public void Load_Propagates_Transitive_Project_References_Through_The_In_Set_Graph()
    {
        // MSBuild propagates ProjectReferences transitively, so Top's compilation must see Bottom's
        // types through Middle. Seeing only direct references, a call from Top to a Bottom type
        // would have no SymbolInfo and the pre-pass would reorder declarations whose call sites it
        // could not rewrite.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var bottomDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Bottom"));

            var middleDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Middle"));

            var topDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Top"));

            WriteRestoredProject(
                bottomDirectory.FullName,
                "Bottom",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    bottomDirectory.FullName,
                    "Widget.cs"),
                "namespace Bottom; public class Widget { }");

            WriteRestoredProject(
                middleDirectory.FullName,
                "Middle",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path.Combine(
                    bottomDirectory.FullName,
                    "Bottom.csproj")}" /></ItemGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    middleDirectory.FullName,
                    "Bridge.cs"),
                "namespace Middle; public class Bridge { }");

            // Top references Middle DIRECTLY but Bottom TRANSITIVELY via Middle.
            WriteRestoredProject(
                topDirectory.FullName,
                "Top",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path.Combine(
                    middleDirectory.FullName,
                    "Middle.csproj")}" /></ItemGroup>
                </Project>
                """);

            var topSource
                = Path.Combine(
                    topDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                topSource,
                """class Program { static void Main() { _ = new Bottom.Widget(); _ = new Middle.Bridge(); } }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        topSource,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single(
                        projectCompilation => projectCompilation
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "Top.csproj",
                                StringComparison.Ordinal))
                    .Compilation;

            Assert.NotEqual(
                TypeKind.Error,
                cSharpCompilation
                    .GetTypeByMetadataName(
                        "Middle.Bridge")!
                    .TypeKind);

            Assert.NotEqual(
                TypeKind.Error,
                cSharpCompilation
                    .GetTypeByMetadataName(
                        "Bottom.Widget")!
                    .TypeKind);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Resolves_Real_References_For_A_NetStandard20_Project()
    {
        // A netstandard2.0 project whose assets carry the restored NETStandard.Library package must
        // load against that package's real (unannotated) reference facade, not the host-runtime
        // TPA, so its ProjectCompilation reports ReferencesAreApproximate == false.
        var netStandardLibraryPackageFolder
            = NetStandardLibraryPackageFolder();

        // The package is a transitive dep of every netstandard2.0 project, so it is in the
        // nuget cache on any machine that has restored one (it is, here and in CI). Assert
        // its presence rather than skipping: a missing package would leave the facade
        // lookup silently untested.
        Assert.NotNull(
            netStandardLibraryPackageFolder);

        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var sourcePath
                = WriteNetStandard20ProjectAgainst(
                    netStandardLibraryPackageFolder,
                    directoryInfo.FullName);

            var loadResult
                = ProjectLoader.Load(
                    [
                        sourcePath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var projectCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single(
                        compilation => compilation
                            .TargetFramework
                            .Moniker
                            == "netstandard2.0");

            Assert.False(
                projectCompilation.ReferencesAreApproximate);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Locates the real NETStandard.Library 2.0.x package the loader will resolve via the
    // assets — NUGET_PACKAGES env, else ~/.nuget/packages — taking the newest 2.0.x present.
    private static string? NetStandardLibraryPackageFolder()
    {
        var nugetPackagesRoot
            = NugetPackagesRoot();

        if (nugetPackagesRoot is null)
        {
            return null;
        }

        var packageRoot
            = Path.Combine(
                nugetPackagesRoot,
                "netstandard.library");

        if (!Directory.Exists(
            packageRoot))
        {
            return null;
        }

        return Directory.EnumerateDirectories(
            packageRoot)
            .Where(
                directory => Path.GetFileName(
                    directory)
                    .StartsWith(
                        "2.0",
                        StringComparison.Ordinal))
            .OrderByDescending(
                directory => directory,
                StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static string? NugetPackagesRoot()
    {
        var nugetPackagesEnvironmentVariable
            = Environment.GetEnvironmentVariable(
                "NUGET_PACKAGES");

        if (!string.IsNullOrEmpty(
            nugetPackagesEnvironmentVariable))
        {
            return nugetPackagesEnvironmentVariable;
        }

        var userProfile
            = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile);

        if (string.IsNullOrEmpty(
            userProfile))
        {
            return null;
        }

        return Path.Combine(
            userProfile,
            ".nuget",
            "packages");
    }

    // Writes a netstandard2.0 project plus a non-stale obj/project.assets.json whose
    // packageFolders + libraries entries point at the REAL restored NETStandard.Library
    // package, so AssetsFile.ResolvePackageFolder("NETStandard.Library") locates it on disk
    // exactly as a real restore would. Returns the written source file path.
    private static string WriteNetStandard20ProjectAgainst(
        string netStandardLibraryPackageFolder,
        string projectDirectory)
    {
        var nugetCacheRoot
            = Path.GetDirectoryName(
                Path.GetDirectoryName(
                    netStandardLibraryPackageFolder))!;

        var packageRelativePath
            = Path.GetRelativePath(
                nugetCacheRoot,
                netStandardLibraryPackageFolder)
                .Replace(
                    Path.DirectorySeparatorChar,
                    '/');

        var packageVersion
            = Path.GetFileName(
                netStandardLibraryPackageFolder);

        var projectPath
            = Path.Combine(
                projectDirectory,
                "Lib.csproj");

        File.WriteAllText(
            projectPath,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var sourcePath
            = Path.Combine(
                projectDirectory,
                "Widget.cs");

        File.WriteAllText(
            sourcePath,
            "namespace Lib; public class Widget { }");

        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj"));

        var assetsPath
            = Path.Combine(
                directoryInfo.FullName,
                "project.assets.json");

        File.WriteAllText(
            assetsPath,
            $$"""
            {
              "targets": { "netstandard2.0": {} },
              "libraries": {
                "NETStandard.Library/{{packageVersion}}": { "path": "{{packageRelativePath}}" }
              },
              "packageFolders": { "{{JsonEscape(
                nugetCacheRoot)}}": {} }
            }
            """);

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));

        return sourcePath;
    }

    // Escapes the two characters that would break a path embedded in a JSON string literal
    // (backslash on Windows paths, double-quote). AOT-safe — no JsonSerializer (the test
    // project treats IL2026 as an error).
    private static string JsonEscape(
        string value)
        => value
            .Replace(
                "\\",
                "\\\\")
            .Replace(
                "\"",
                "\\\"");

    [Fact]
    public void Load_Synthesizes_InternalsVisibleTo_So_A_Granted_Internal_Is_Accessible()
    {
        // The SDK turns `<InternalsVisibleTo Include="LibTests" />` into an assembly attribute in a
        // generated obj/ file csf never compiles, so without synthesis LibTests' use of the
        // internal `Lib.Secret` reports CS0122. The test below is the negative control.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libTestsSource
                = WriteInternalsVisibleToProjectPair(
                    grantInternalsVisibility: true,
                    rootDirectory: directoryInfo.FullName);

            Assert.DoesNotContain(
                ConsumingProjectDiagnostics(
                    libTestsSource),
                diagnostic => IsInaccessibleSecretDiagnostic(
                    diagnostic));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Without_InternalsVisibleTo_Leaves_The_Internal_Inaccessible()
    {
        // Negative control for the test above: without the grant the internal is inaccessible and
        // CS0122 is reported, so the positive test passes because of the synthesized grant.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libTestsSource
                = WriteInternalsVisibleToProjectPair(
                    grantInternalsVisibility: false,
                    rootDirectory: directoryInfo.FullName);

            Assert.Contains(
                ConsumingProjectDiagnostics(
                    libTestsSource),
                diagnostic => IsInaccessibleSecretDiagnostic(
                    diagnostic));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Lays out a library `Lib` with an `internal class Secret` and a `LibTests` project that
    // references it and uses `Lib.Secret`, granting it internals when
    // <paramref name="grantInternalsVisibility"/> is true. With no project.restore.projectName in the
    // fabricated assets, the file stem `LibTests` becomes the assembly name, the name the grant
    // targets. Returns the path of the `LibTests` source file.
    private static string WriteInternalsVisibleToProjectPair(
        bool grantInternalsVisibility,
        string rootDirectory)
    {
        var libDirectory
            = Directory.CreateDirectory(
                Path.Combine(
                    rootDirectory,
                    "Lib"));

        var libTestsDirectory
            = Directory.CreateDirectory(
                Path.Combine(
                    rootDirectory,
                    "LibTests"));

        var internalsVisibleToItemGroup
            = grantInternalsVisibility
            ? """<ItemGroup><InternalsVisibleTo Include="LibTests" /></ItemGroup>"""
            : string.Empty;

        WriteRestoredProject(
            libDirectory.FullName,
            "Lib",
            projectXml: $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
              {internalsVisibleToItemGroup}
            </Project>
            """);

        File.WriteAllText(
            Path.Combine(
                libDirectory.FullName,
                "Secret.cs"),
            "namespace Lib; internal class Secret { }");

        WriteRestoredProject(
            libTestsDirectory.FullName,
            "LibTests",
            projectXml: $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="{Path.Combine(
                libDirectory.FullName,
                "Lib.csproj")}" /></ItemGroup>
            </Project>
            """);

        var libTestsSource
            = Path.Combine(
                libTestsDirectory.FullName,
                "SecretUser.cs");

        File.WriteAllText(
            libTestsSource,
            """namespace LibTests; class SecretUser { static object Use() => new Lib.Secret(); }""");

        return libTestsSource;
    }

    // Writes a project plus a minimal non-stale obj/project.assets.json so the loader
    // treats it as already restored.
    private static void WriteRestoredProject(
        string projectDirectory,
        string projectName,
        string projectXml)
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

        File.WriteAllText(
            assetsPath,
            """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));
    }

    // Builds and binds the `LibTests` source file in the loaded set and returns the
    // SemanticModel diagnostics for its tree — the place a CS0122 on `Lib.Secret`
    // surfaces when the internal is inaccessible.
    private static System.Collections.Immutable.ImmutableArray<Diagnostic> ConsumingProjectDiagnostics(
        string libTestsSource)
    {
        var loadResult
            = ProjectLoader.Load(
                [
                    libTestsSource,
                ]);

        Assert.NotNull(
            loadResult.Model);

        var cSharpCompilation
            = loadResult
                .Model
                .Compilations
                .Single(
                    projectCompilation => projectCompilation
                        .Project
                        .ProjectFilePath
                        .EndsWith(
                            "LibTests.csproj",
                            StringComparison.Ordinal))
                .Compilation;

        var syntaxTree
            = cSharpCompilation
                .SyntaxTrees
                .Single(
                    tree => tree.FilePath == libTestsSource);

        return cSharpCompilation
            .GetSemanticModel(
                syntaxTree)
            .GetDiagnostics();
    }

    // Matched on the id and the symbol, so an unrelated CS0122 cannot mask the result. Roslyn names
    // the symbol by its short name ('Secret'), not 'Lib.Secret'.
    private static bool IsInaccessibleSecretDiagnostic(
        Diagnostic diagnostic)
        => diagnostic.Id == "CS0122"
        && diagnostic
            .GetMessage(
                System.Globalization.CultureInfo.InvariantCulture)
            .Contains(
                "'Secret'",
                StringComparison.Ordinal);
}
