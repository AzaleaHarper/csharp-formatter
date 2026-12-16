using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// Builds a Roslyn <see cref="CSharpCompilation"/> from a set of <see cref="SyntaxTree"/>s
/// plus the runtime's reference assemblies, with no <c>MSBuildWorkspace</c> and no
/// <c>.csproj</c> load.
/// </summary>
/// <remarks>
/// <para>
/// <c>MSBuildWorkspace</c> evaluates MSBuild projects via reflection at runtime, which
/// NativeAOT forbids. Instead the references are the host's BCL reference assemblies
/// (<see cref="Loading.FrameworkReferences.HostBclRefAssemblies"/>: the installed
/// <c>Microsoft.NETCore.App.Ref</c> pack, else the runtime's own loaded assemblies), so the
/// compilation sees the BCL without touching MSBuild. The pack is the same for the JIT build
/// and the NativeAOT binary on one machine; the runtime's loaded assemblies, the only source
/// before, are empty under NativeAOT, which bound nothing and formatted 22 of csf's golden
/// inputs differently from the JIT build (audit AOT1).
/// </para>
/// <para>
/// This is deliberately <em>less</em> accurate than a full project load: it has no
/// project-specific references and no preprocessor defines. It is enough for the spec
/// § 4.12 mechanical rewrites, all of which only need the BCL and the file's own symbols.
/// The project loader (workspace mode) supplies a richer compilation.
/// </para>
/// </remarks>
public static class FileSetCompilation
{
    private const string AssemblyName
        = "Csf.Workspace.FileSet";

    /// <summary>
    /// The host's BCL reference set. It never changes within a process run, so it is built
    /// once and reused.
    /// </summary>
    private static readonly Lazy<ImmutableArray<MetadataReference>>
        PlatformReferences
            = new(
                LoadPlatformReferences);

    /// <summary>Builds a compilation containing exactly the given syntax trees.</summary>
    public static CSharpCompilation Create(
        IEnumerable<SyntaxTree> syntaxTrees)
        => Create(NullableContextOptions.Disable, syntaxTrees);

    /// <summary>
    /// Builds a compilation containing exactly the given syntax trees under an explicit
    /// <paramref name="nullableContextOptions"/>. The BCL-only fallback uses
    /// <see cref="NullableContextOptions.Disable"/> (the project loader supplies the real
    /// per-project nullable context); a nullable-AWARE context is requested by tests that
    /// must exercise the model's nullable annotations / flow state.
    /// </summary>
    public static CSharpCompilation Create(
        NullableContextOptions nullableContextOptions,
        IEnumerable<SyntaxTree> syntaxTrees)
        => CSharpCompilation
            .Create(
                assemblyName: AssemblyName,
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: nullableContextOptions),
                references: PlatformReferences.Value,
                syntaxTrees: syntaxTrees);

    /// <summary>
    /// Builds an empty compilation carrying the platform references but no syntax
    /// trees. Callers that issue many single-tree semantic-model requests reuse one
    /// such compilation and swap the tree in (see <see cref="SemanticModelProvider"/>),
    /// so the BCL reference assemblies are decoded once per process rather than once
    /// per request.
    /// </summary>
    public static CSharpCompilation CreateEmpty()
        => Create(
            []);

    private static ImmutableArray<MetadataReference> LoadPlatformReferences()
    {
        var paths
            = Loading
                .FrameworkReferences
                .HostBclRefAssemblies(
                    out _);

        if (paths.Count == 0)
        {
            // No reference pack and no runtime to borrow from: a NativeAOT binary on a machine
            // without a .NET SDK. Said once, where it used to bind nothing in silence.
            Console
                .Error
                .WriteLine(
                    "csf: no .NET reference assemblies were found (set DOTNET_ROOT, or put dotnet on PATH): files outside a project are formatted without type information");
        }

        var references
            = ImmutableArray.CreateBuilder<MetadataReference>();

        foreach (var path in paths)
        {
            AddReferenceIfReadable(
                path,
                references);
        }

        return references
            .ToImmutable();
    }

    private static void AddReferenceIfReadable(
        string path,
        ImmutableArray<MetadataReference>.Builder references)
    {
        if (!File
            .Exists(
                path))
        {
            return;
        }

        references
            .Add(
                Loading
                    .MetadataReferenceCache
                    .Get(
                        path));
    }
}
