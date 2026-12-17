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
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Lib.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            // A typical SDK build output layout: bin/<Config>/<TFM>/<AssemblyName>.dll.
            var outputDir
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "bin",
                                "Debug",
                                "net9.0"));

            var dllPath
                = Path
                    .Combine(
                        outputDir
                            .FullName,
                        "Lib.dll");

            File
                .WriteAllBytes(
                    dllPath,
                    []);

            var resolved
                = ProjectLoader
                    .ExternalProjectReferenceAssembly(
                        projectPath,
                        new TargetFramework(
                            "net9.0"));

            Assert
                .Equal(
                    Path
                        .GetFullPath(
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
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Lib.csproj");

            File
                .WriteAllText(
                    projectPath,
                    "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            Assert
                .Null(
                    ProjectLoader
                        .ExternalProjectReferenceAssembly(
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
                directoryInfo
                    .FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Holder.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Holder { private long field = 7; public long P { get => field; } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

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

            Assert
                .Equal(
                    Microsoft
                        .CodeAnalysis
                        .CSharp
                        .LanguageVersion
                        .CSharp13,
                    ((Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)syntaxTree
                        .Options)
                        .LanguageVersion);

            var read
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ArrowExpressionClauseSyntax>()
                    .Single()
                    .Expression;

            Assert
                .Equal(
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
        // The project opts into nullable reference types. csf must reflect that in the
        // Compilation it builds, so the SemanticModel reports each reference type's real
        // annotation (Annotated for `string?`, NotAnnotated for `string`) rather than the
        // oblivious `None` it returns when the compilation is nullable-disabled. The
        // semantic cleanup rewriters (RedundantCast, VarVsExplicit) read these annotations.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo
                    .FullName,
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
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    """class C { string M(string? s) => s ?? ""; string N(string x) => x; }""");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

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

            Assert
                .Equal(
                    NullableAnnotation.Annotated,
                    parameters
                        .Single(
                            parameter => parameter.Name == "s")
                        .NullableAnnotation);

            Assert
                .Equal(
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
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Lib"));

            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "App"));

            WriteRestoredProject(
                libDirectory
                    .FullName,
                "Lib",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            libDirectory
                                .FullName,
                            "Widget.cs"),
                    "namespace Lib; public class Widget { }");

            WriteRestoredProject(
                appDirectory
                    .FullName,
                "App",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path
                    .Combine(
                        libDirectory
                            .FullName,
                        "Lib.csproj")}" /></ItemGroup>
                </Project>
                """);

            var appSource
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    appSource,
                    "class Program { static void Main() { _ = new Lib.Widget(); } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            appSource
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            // One compilation per project: App's and Lib's.
            Assert
                .Equal(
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

            Assert
                .NotNull(
                    iNamedTypeSymbol);

            Assert
                .NotEqual(
                    TypeKind.Error,
                    iNamedTypeSymbol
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
    public void Load_Builds_One_Compilation_Per_Tfm_When_Assets_Are_Present()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo
                    .FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            var workspaceModel
                = loadResult
                    .Model;

            Assert
                .Equal(
                    [
                        new TargetFramework(
                            "net9.0")
                    ],
                    workspaceModel
                        .Compilations
                        .Select(
                            compilation => compilation
                                .TargetFramework));

            Assert
                .Equal(
                    [
                        sourcePath
                    ],
                    workspaceModel
                        .FormattingScope);

            Assert
                .Contains(
                    sourcePath,
                    workspaceModel
                        .Universe);

            Assert
                .Single(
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
        // Resilient contract: a ProjectReference to a .csproj that does not exist on disk
        // no longer aborts the whole run. App itself restores and parses fine, so it builds
        // a compilation and the model is PUBLISHED — but the dangling reference resolves to
        // nothing (AddProjectReference returns false), so App is classified Degraded. Its
        // own files still get a (degraded) model; the per-file rules self-veto on its errors
        // and reorder self-limits to the sound set. (SolutionLocator's File.Exists guard
        // keeps the phantom Missing.csproj out of the loaded set, so it surfaces purely as
        // an unresolved out-of-set edge.)
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo
                    .FullName,
                "App",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="Missing\Missing.csproj" /></ItemGroup>
                </Project>
                """);

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            // The model is published (App loaded), not null as in the old all-or-nothing path.
            Assert
                .NotNull(
                    loadResult
                        .Model);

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

            Assert
                .Equal(
                    ProjectSoundness.Degraded,
                    projectLoadOutcome
                        .Soundness);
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
        // Resilient contract: a project whose restore output is missing/unreadable no longer
        // disables the whole run. `Broken` parses fine but its assets file is unreadable, so
        // it is classified Failed (no compilation, but it still appears in Outcomes so version
        // gates can read its declared C# version). Its independent sibling `Sound` loads
        // normally and stays Sound, and the model IS published — the old all-or-nothing path
        // returned a null model for any restore problem anywhere in the set.
        //
        // The Broken assets file is written CORRUPT-but-fresh on purpose: present (so the
        // best-effort restore never fires for it) and newer than its .csproj (so it is not
        // stale), but malformed JSON so AssetsFile.Parse throws — a fully deterministic Failed
        // that does not depend on `dotnet restore`'s machine-specific behaviour for a bad
        // package (a known source of flakiness).
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var soundDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Sound"));

            var brokenDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Broken"));

            WriteRestoredProject(
                soundDirectory
                    .FullName,
                "Sound",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            var soundSource
                = Path
                    .Combine(
                        soundDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    soundSource,
                    "class Program { static void Main() { } }");

            var brokenSource
                = WriteProjectWithCorruptAssets(
                    brokenDirectory
                        .FullName);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            brokenSource,
                            soundSource
                        ]);

            // The model is published because `Sound` loaded — not null as in the old path.
            Assert
                .NotNull(
                    loadResult
                        .Model);

            Assert
                .Equal(
                    ProjectSoundness.Failed,
                    OutcomeFor(
                        loadResult
                            .Model,
                        "Broken.csproj")
                        .Soundness);

            Assert
                .Equal(
                    ProjectSoundness.Sound,
                    OutcomeFor(
                        loadResult
                            .Model,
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

    // Writes a parseable Broken.csproj under <paramref name="projectDirectory"/> plus a
    // CORRUPT-but-fresh obj/project.assets.json (malformed JSON, newer than the .csproj so
    // it is not stale, so the loader reads it WITHOUT triggering a restore and AssetsFile.Parse
    // throws → the project is classified Failed). Returns the path of its .cs source.
    private static string WriteProjectWithCorruptAssets(
        string projectDirectory)
    {
        var projectPath
            = Path
                .Combine(
                    projectDirectory,
                    "Broken.csproj");

        File
            .WriteAllText(
                projectPath,
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var directoryInfo
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            projectDirectory,
                            "obj"));

        var assetsPath
            = Path
                .Combine(
                    directoryInfo
                        .FullName,
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                "{ this is not valid json");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));

        var sourcePath
            = Path
                .Combine(
                    projectDirectory,
                    "Broken.cs");

        File
            .WriteAllText(
                sourcePath,
                "class Broken { }");

        return sourcePath;
    }

    // The single load outcome whose project file ends with <paramref name="projectFileName"/>.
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
        // Regression for B2: prior to per-(project, TFM) compilations the loader
        // lumped every project's syntax trees into one FileSetCompilation per TFM,
        // so a `global using X = Foo` declared in any project became visible from
        // every file in every project at the same TFM. The whole-set parameter-
        // reorder pass would then bind the bare name `X` at a call site to the
        // foreign alias's target type rather than the file's lexically-imported
        // type — silently corrupting cross-project rewrites.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Lib"));

            var sidecarDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Sidecar"));

            // Lib defines its own Widget type and a Program that names it bare.
            WriteRestoredProject(
                libDirectory
                    .FullName,
                "Lib",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            libDirectory
                                .FullName,
                            "Widget.cs"),
                    "namespace Lib; public class Widget { }");

            var libProgramSource
                = Path
                    .Combine(
                        libDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    libProgramSource,
                    "namespace Lib; class Program { static void M() { _ = new Widget(); } }");

            // Sidecar is a PEER project Lib does NOT reference. Its global using
            // aliases the bare name `Widget` to a foreign type. If the loader's
            // compilations are properly per-project, Lib's compilation must not
            // see this alias.
            WriteRestoredProject(
                sidecarDirectory
                    .FullName,
                "Sidecar",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            sidecarDirectory
                                .FullName,
                            "GlobalUsings.cs"),
                    "global using Widget = System.String;");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            libProgramSource
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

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

            // The bare `Widget` MUST bind to Lib.Widget, not to System.String
            // (the Sidecar's global-using alias target). Pre-refactor, it bound
            // to System.String because the alias polluted Lib's compilation.
            Assert
                .Equal(
                    "Lib.Widget",
                    typeInfo
                        .Type
                        ?.ToDisplayString());
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // #237 end-to-end at the loader level. A project shaped EXACTLY like Newtonsoft.Json:
    // two condition-guarded <TargetFrameworks> elements where the complementary branch holds
    // a bare `$(...)` property, plus a `#if !HAVE_DIAG`-guarded polyfill type that shadows a
    // BCL type when the define is absent. The consumer file uses the BCL type through
    // `using System.Diagnostics;` in ACTIVE code (no #if).
    //
    // BEFORE the TargetFrameworkValues `$(...)` filter, csf manufactured a phantom
    // `$(LibraryFrameworks)` TargetFramework; `$` sorts before every letter, so that phantom
    // compilation was Compilations[0] — the one SemanticModelProvider binds every file
    // against. The phantom carries NO DefineConstants, so its `#if !HAVE_DIAG` polyfill was
    // ACTIVE and `TraceLevel` bound to the local `App.TraceLevel` polyfill, NOT
    // `System.Diagnostics.TraceLevel`. `using System.Diagnostics;` then looked unnecessary
    // (CS8019) and unused_using deleted it — breaking the real net8.0 build, which defines
    // HAVE_DIAG (polyfill OFF) and needs the using. This test pins the post-fix invariant:
    // NO phantom compilation, and the picked-[0] compilation binds `TraceLevel` to the BCL
    // type with NO CS8019 on the using — so the using is correctly KEPT.
    [Fact]
    public void Load_Multi_Tfm_With_Conditional_Property_Tfms_Does_Not_Flag_A_Using_A_Real_Tfm_Needs()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteMultiTfmRestoredProject(
                directoryInfo
                    .FullName);

            // The polyfill: under any TFM WITHOUT HAVE_DIAG, `App.TraceLevel` exists and
            // shadows the BCL type for an unqualified `TraceLevel`. net8.0 defines HAVE_DIAG,
            // so the polyfill is disabled there and `TraceLevel` is the BCL one.
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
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
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Consumer.cs");

            File
                .WriteAllText(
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
                = ProjectLoader
                    .Load(
                        [
                            consumerPath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            var containing
                = loadResult
                    .Model
                    .ProjectCompilationsContaining(
                        consumerPath);

            // No phantom `$(...)` compilation survives the loader.
            Assert
                .DoesNotContain(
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

            Assert
                .False(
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
            Assert
                .Equal(
                    "System.Diagnostics",
                    iSymbol
                        ?.ContainingNamespace
                        ?.ToString());

            Assert
                .DoesNotContain(
                    semanticModel
                        .GetDiagnostics(),
                    diagnostic => diagnostic.Id == "CS8019");
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A Newtonsoft.Json-shaped project: TFM set chosen by two condition-guarded
    // <TargetFrameworks> (the real list vs. the bare `$(LibraryFrameworks)` complement), and a
    // <DefineConstants> that adds HAVE_DIAG only under net8.0. A non-stale net8.0 assets file
    // skips restore.
    private static void WriteMultiTfmRestoredProject(
        string projectDirectory)
    {
        var projectPath
            = Path
                .Combine(
                    projectDirectory,
                    "App.csproj");

        File
            .WriteAllText(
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
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            projectDirectory,
                            "obj"));

        var assetsPath
            = Path
                .Combine(
                    directoryInfo
                        .FullName,
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                """{ "targets": { "net8.0": {} }, "libraries": {}, "packageFolders": {} }""");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));
    }

    // net20: the all-numeric case — the original #240 repro, where the old Ordinal sort put
    //   the alphabetically-first moniker (net20 < net9.0) at [0].
    // net48: the load-bearing review invariant — net48 must NOT be mis-read as version 48 and
    //   sorted ABOVE net9.0. The NetVersion regex requires a dot (net{N}.{M}), so net48 parses
    //   to null and ranks below every resolvable netX.0; a regex tweak that dropped the dot
    //   would silently break this without the row.
    // netstandard2.0: the cross-family invariant — netstandard must rank BELOW netX.0, even
    //   though "netstandard2.0" sorts after "net9.0" only by coincidence of letters.
    [Theory]
    [InlineData("net20;net9.0")]
    [InlineData("net48;net9.0")]
    [InlineData("netstandard2.0;net9.0")]
    public void Load_Orders_The_Newest_Resolvable_Tfm_First_For_A_Multi_Tfm_Project(
        string targetFrameworks)
    {
        // #240: SemanticModelProvider binds every file against Compilations[0]. For a
        // multi-TFM project the old (ProjectFilePath, Moniker) Ordinal sort put the
        // ALPHABETICALLY-first moniker there — a legacy/standard framework csf resolves via
        // the TPA fallback only, so the per-file semantic rules bound against an under-resolved
        // model. The loader must instead order the NEWEST RESOLVABLE TFM (the highest
        // net{N}.{M}, which gets a real ref pack) first; non-net{N}.{M} monikers (net48,
        // netstandard2.0, net20) all carry no parseable NetVersion and rank last.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            WriteRestoredProject(
                directoryInfo
                    .FullName,
                "App",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFrameworks>{targetFrameworks}</TargetFrameworks></PropertyGroup>
                </Project>
                """);

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            var workspaceModel
                = loadResult
                    .Model;

            // Both TFMs build a compilation; ordering is what changed.
            Assert
                .Equal(
                    2,
                    workspaceModel
                        .Compilations
                        .Count);

            // Compilations[0] — the one SemanticModelProvider binds every file against —
            // is the newest resolvable TFM (net9.0), NOT the alphabetically-first / legacy /
            // netstandard moniker.
            Assert
                .Equal(
                    new TargetFramework(
                        "net9.0"),
                    workspaceModel
                        .Compilations[0]
                        .TargetFramework);

            // And ProjectCompilationsContaining (which preserves Compilations order, so
            // [0] is what TryWorkspaceModel takes) agrees for the file itself.
            Assert
                .Equal(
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
        // A non-`.Web` Microsoft.NET.Sdk project lists only Microsoft.NETCore.App under
        // frameworkReferences, so an ASP.NET Core type used here arrives transitively as
        // the package Microsoft.AspNetCore.Http.Features 2.3.0 — a netstandard2.0 facade
        // with NO NullableAttribute. Before the ref-pack swap, csf bound ISession from
        // that oblivious facade, so ISession.TryGetValue's `out byte[] value` parameter
        // read as NullableAnnotation.None. The real `dotnet build` resolves that assembly
        // from the ANNOTATED Microsoft.AspNetCore.App shared framework, where the
        // parameter is `out byte[]?` (Annotated). The loader now swaps the facade for the
        // installed ref-pack DLL, so the SemanticModel reports Annotated — matching the
        // build, which the semantic cleanup rewriters (RedundantCast, VarVsExplicit)
        // depend on. Needs a REAL restore (so the facade lands in assets) under /var/tmp,
        // and skips cleanly if the AspNetCore.App ref-pack is not installed.
        if (!IsAspNetCoreHttpFeaturesRefPackIsInstalled())
        {
            return;
        }

        var directoryInfo
            = CreateVarTmpSubdirectory();

        try
        {
            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "App"));

            File
                .WriteAllText(
                    Path
                        .Combine(
                            appDirectory
                                .FullName,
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
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            // ISession lives in namespace Microsoft.AspNetCore.Http (NOT .Http.Features,
            // despite shipping in the Http.Features assembly), in both the facade and the
            // ref-pack.
            File
                .WriteAllText(
                    sourcePath,
                    """
                using Microsoft.AspNetCore.Http;
                class C { void M(ISession session) { session.TryGetValue("k", out var v); } }
                """);

            Assert
                .True(
                    RestoreUnderVarTmp(
                        appDirectory
                            .FullName),
                    "dotnet restore failed for the facade-package test project");

            var iParameterSymbol
                = TryGetValueOutParameter(
                    sourcePath);

            // The fix's payload: the out-parameter is `byte[]?` (Annotated), as the
            // annotated ref-pack declares — not the oblivious facade's `None`.
            Assert
                .Equal(
                    NullableAnnotation.Annotated,
                    iParameterSymbol
                        .NullableAnnotation);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // True when the Microsoft.AspNetCore.App ref-pack that ships the annotated
    // Microsoft.AspNetCore.Http.Features assembly is installed for net9.0. The swap
    // can only fire when the ref-pack exists, so the test self-skips otherwise rather
    // than failing on a machine without the ASP.NET Core targeting pack.
    private static bool IsAspNetCoreHttpFeaturesRefPackIsInstalled()
        => FrameworkReferences
            .SharedFrameworkAssembliesByName(
                new TargetFramework(
                    "net9.0"))
            .ContainsKey(
                "Microsoft.AspNetCore.Http.Features");

    // A temp directory under /var/tmp (the main drive), NOT Directory.CreateTempSubdirectory's
    // /tmp — a small tmpfs that a real `dotnet restore` (obj/, NuGet assets) can fill.
    private static DirectoryInfo CreateVarTmpSubdirectory()
        => Directory
            .CreateDirectory(
                Path
                    .Combine(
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

        processStartInfo
            .Environment["TMPDIR"]
            = "/var/tmp";

        using var process
            = System
                .Diagnostics
                .Process
                .Start(
                    processStartInfo)!;

        process
            .WaitForExit();

        return process.ExitCode == 0;
    }

    // Loads the project owning <paramref name="sourcePath"/> and returns the `out`
    // parameter symbol of the ISession.TryGetValue(string, out byte[]) call in that file
    // — the parameter whose annotation distinguishes the oblivious facade (None) from the
    // annotated ref-pack (Annotated).
    private static IParameterSymbol TryGetValueOutParameter(
        string sourcePath)
    {
        var loadResult
            = ProjectLoader
                .Load(
                    [
                        sourcePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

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
        // MSBuild propagates ProjectReferences transitively: Top references
        // Middle, Middle references Bottom — Top's compilation sees Bottom's
        // types via the metadata-reference flow. Without transitive walking,
        // csf's per-(project, TFM) compilations would only see direct refs;
        // a call from Top to a Bottom-owned type would return null SymbolInfo
        // and the pre-pass would reorder declarations whose call sites it
        // couldn't rewrite.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var bottomDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Bottom"));

            var middleDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Middle"));

            var topDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Top"));

            WriteRestoredProject(
                bottomDirectory
                    .FullName,
                "Bottom",
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            bottomDirectory
                                .FullName,
                            "Widget.cs"),
                    "namespace Bottom; public class Widget { }");

            WriteRestoredProject(
                middleDirectory
                    .FullName,
                "Middle",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path
                    .Combine(
                        bottomDirectory
                            .FullName,
                        "Bottom.csproj")}" /></ItemGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            middleDirectory
                                .FullName,
                            "Bridge.cs"),
                    "namespace Middle; public class Bridge { }");

            // Top references Middle DIRECTLY but Bottom TRANSITIVELY via Middle.
            WriteRestoredProject(
                topDirectory
                    .FullName,
                "Top",
                projectXml: $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="{Path
                    .Combine(
                        middleDirectory
                            .FullName,
                        "Middle.csproj")}" /></ItemGroup>
                </Project>
                """);

            var topSource
                = Path
                    .Combine(
                        topDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    topSource,
                    """class Program { static void Main() { _ = new Bottom.Widget(); _ = new Middle.Bridge(); } }""");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            topSource
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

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

            // Both directly-referenced (Middle) AND transitively-referenced
            // (Bottom) types must resolve from Top's compilation.
            Assert
                .NotEqual(
                    TypeKind.Error,
                    cSharpCompilation
                        .GetTypeByMetadataName(
                            "Middle.Bridge")!
                        .TypeKind);

            Assert
                .NotEqual(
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
        // A netstandard2.0 project whose assets carry the restored NETStandard.Library
        // package must load against that package's REAL (unannotated) reference facade —
        // not the host-runtime TPA. The loader threads the package folder
        // (AssetsFile.ResolvePackageFolder → FrameworkReferences.RefAssemblies), so the
        // resulting ProjectCompilation reports ReferencesAreApproximate == false and the
        // §6 host-fallback floor relaxes (#250 slice 2). Before the wire-through this was
        // true (netstandard2.0 always fell back to the host TPA).
        var netStandardLibraryPackageFolder
            = NetStandardLibraryPackageFolder();

        // The package is a transitive dep of every netstandard2.0 project, so it is in the
        // nuget cache on any machine that has restored one (it is, here and in CI). Assert
        // its presence rather than skipping: a missing package would make the wire-through
        // silently untested, which is the regression this test exists to catch.
        Assert
            .NotNull(
                netStandardLibraryPackageFolder);

        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var sourcePath
                = WriteNetStandard20ProjectAgainst(
                    netStandardLibraryPackageFolder,
                    directoryInfo
                        .FullName);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            var projectCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single(
                        compilation => compilation
                            .TargetFramework
                            .Moniker
                            == "netstandard2.0");

            Assert
                .False(
                    projectCompilation
                        .ReferencesAreApproximate);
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
            = Path
                .Combine(
                    nugetPackagesRoot,
                    "netstandard.library");

        if (!Directory
            .Exists(
                packageRoot))
        {
            return null;
        }

        return Directory
            .EnumerateDirectories(
                packageRoot)
            .Where(
                directory => Path
                    .GetFileName(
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
            = Environment
                .GetEnvironmentVariable(
                    "NUGET_PACKAGES");

        if (!string
            .IsNullOrEmpty(
                nugetPackagesEnvironmentVariable))
        {
            return nugetPackagesEnvironmentVariable;
        }

        var userProfile
            = Environment
                .GetFolderPath(
                    Environment
                        .SpecialFolder
                        .UserProfile);

        if (string
            .IsNullOrEmpty(
                userProfile))
        {
            return null;
        }

        return Path
            .Combine(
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
            = Path
                .GetDirectoryName(
                    Path
                        .GetDirectoryName(
                            netStandardLibraryPackageFolder))!;

        var packageRelativePath
            = Path
                .GetRelativePath(
                    nugetCacheRoot,
                    netStandardLibraryPackageFolder)
                .Replace(
                    Path.DirectorySeparatorChar,
                    '/');

        var packageVersion
            = Path
                .GetFileName(
                    netStandardLibraryPackageFolder);

        var projectPath
            = Path
                .Combine(
                    projectDirectory,
                    "Lib.csproj");

        File
            .WriteAllText(
                projectPath,
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        var sourcePath
            = Path
                .Combine(
                    projectDirectory,
                    "Widget.cs");

        File
            .WriteAllText(
                sourcePath,
                "namespace Lib; public class Widget { }");

        var directoryInfo
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            projectDirectory,
                            "obj"));

        var assetsPath
            = Path
                .Combine(
                    directoryInfo
                        .FullName,
                    "project.assets.json");

        File
            .WriteAllText(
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

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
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
        // `Lib` declares `<InternalsVisibleTo Include="LibTests" />`. The SDK turns that
        // item into `[assembly: InternalsVisibleTo("LibTests")]` in a generated obj/
        // AssemblyAttributes file csf never compiles, so without synthesis the
        // CompilationReference to Lib grants internals to nobody and LibTests' use of
        // `Lib.Secret` reports CS0122 "inaccessible". This asserts the synthesized
        // attribute makes the internal accessible (no CS0122). The companion test below
        // proves the SAME setup WITHOUT the grant DOES report CS0122 — i.e. the
        // synthesis, not some other accident, is what grants access.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libTestsSource
                = WriteInternalsVisibleToProjectPair(
                    grantInternalsVisibility: true,
                    rootDirectory: directoryInfo
                        .FullName);

            Assert
                .DoesNotContain(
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
        // The negative control for the test above: identical two-project layout, but
        // `Lib` omits the `<InternalsVisibleTo>` grant. The internal `Lib.Secret` is
        // then genuinely inaccessible from `LibTests`, so the SemanticModel reports
        // CS0122 — confirming the positive test passes because of the synthesized grant
        // and not because the internal was somehow visible regardless.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var libTestsSource
                = WriteInternalsVisibleToProjectPair(
                    grantInternalsVisibility: false,
                    rootDirectory: directoryInfo
                        .FullName);

            Assert
                .Contains(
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

    // Lays out a two-project set under <paramref name="rootDirectory"/>: a library
    // `Lib` with an `internal class Secret`, and a `LibTests` project that references
    // `Lib` and uses `Lib.Secret`. When <paramref name="grantInternalsVisibility"/> is
    // true, `Lib` declares `<InternalsVisibleTo Include="LibTests" />`. The consuming
    // project's filename stem is `LibTests`, which (with no project.restore.projectName
    // in the fabricated assets) becomes the compilation's assembly name — exactly the
    // name the grant targets. Returns the path of the `LibTests` source file.
    private static string WriteInternalsVisibleToProjectPair(
        bool grantInternalsVisibility,
        string rootDirectory)
    {
        var libDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            rootDirectory,
                            "Lib"));

        var libTestsDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            rootDirectory,
                            "LibTests"));

        var internalsVisibleToItemGroup
            = grantInternalsVisibility
                ? """<ItemGroup><InternalsVisibleTo Include="LibTests" /></ItemGroup>"""
                : string.Empty;

        WriteRestoredProject(
            libDirectory
                .FullName,
            "Lib",
            projectXml: $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
              {internalsVisibleToItemGroup}
            </Project>
            """);

        File
            .WriteAllText(
                Path
                    .Combine(
                        libDirectory
                            .FullName,
                        "Secret.cs"),
                "namespace Lib; internal class Secret { }");

        WriteRestoredProject(
            libTestsDirectory
                .FullName,
            "LibTests",
            projectXml: $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="{Path
                .Combine(
                    libDirectory
                        .FullName,
                    "Lib.csproj")}" /></ItemGroup>
            </Project>
            """);

        var libTestsSource
            = Path
                .Combine(
                    libTestsDirectory
                        .FullName,
                    "SecretUser.cs");

        File
            .WriteAllText(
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
            = Path
                .Combine(
                    projectDirectory,
                    $"{projectName}.csproj");

        File
            .WriteAllText(
                projectPath,
                projectXml);

        var directoryInfo
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            projectDirectory,
                            "obj"));

        var assetsPath
            = Path
                .Combine(
                    directoryInfo
                        .FullName,
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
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
            = ProjectLoader
                .Load(
                    [
                        libTestsSource
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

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

    // True when a diagnostic is the CS0122 "'Secret' is inaccessible due to its
    // protection level" error — the symptom csf's IVT synthesis cures. Matched on the private codebase
    // PLUS the referenced symbol so an unrelated CS0122 elsewhere can't mask the
    // result. Roslyn renders the symbol in CS0122 by its SHORT name ('Secret'), not
    // the fully-qualified 'Lib.Secret', so the substring match uses the short name.
    private static bool IsInaccessibleSecretDiagnostic(
        Diagnostic diagnostic)
        => diagnostic.Id == "CS0122"
            && diagnostic
                .GetMessage(
                    System
                        .Globalization
                        .CultureInfo
                        .InvariantCulture)
                .Contains(
                    "'Secret'",
                    StringComparison.Ordinal);
}
