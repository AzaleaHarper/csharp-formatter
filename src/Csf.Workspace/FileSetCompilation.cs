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
/// <c>MSBuildWorkspace</c> evaluates projects by reflection, which NativeAOT forbids, so
/// the references are the host's BCL reference assemblies
/// (<see cref="Loading.FrameworkReferences.HostBclRefAssemblies"/>): the installed
/// reference pack, which the JIT build and the NativeAOT binary share on one machine, else
/// the runtime's loaded assemblies, which are empty under NativeAOT. The SDK's implicit
/// usings come along as global usings (<see cref="ImplicitUsings"/>), so a file's framework
/// names bind as they do in its project. Without project references or defines this is
/// less accurate than a project load, but it is enough for the spec § 12 rewrites on a lone
/// file, which need only the BCL and the file's own symbols.
/// </remarks>
public static class FileSetCompilation
{
    private const string AssemblyName
        = "Csf.Workspace.FileSet";

    private static readonly Lazy<ImmutableArray<MetadataReference>>
        PlatformReferences
            = new(
                LoadPlatformReferences);

    public static CSharpCompilation Create(
        IEnumerable<SyntaxTree> syntaxTrees)
        => Create(
            NullableContextOptions.Disable,
            syntaxTrees);

    /// <summary>
    /// Builds a compilation of the given trees under <paramref name="nullableContextOptions"/>.
    /// The lone-file path passes <see cref="NullableContextOptions.Disable"/>, since only a
    /// project load knows the real nullable context; tests of nullable flow state ask for more.
    /// </summary>
    public static CSharpCompilation Create(
        NullableContextOptions nullableContextOptions,
        IEnumerable<SyntaxTree> syntaxTrees)
        => WithTrees(
            CreateEmpty(
                nullableContextOptions),
            syntaxTrees);

    /// <summary>
    /// A compilation with the platform references and no trees, for callers that add one
    /// tree per request through <see cref="WithTrees"/> (<see cref="SemanticModelProvider"/>)
    /// so the BCL is decoded once per process rather than once per request.
    /// </summary>
    public static CSharpCompilation CreateEmpty()
        => CreateEmpty(
            NullableContextOptions.Disable);

    private static CSharpCompilation CreateEmpty(
        NullableContextOptions nullableContextOptions)
        => CSharpCompilation.Create(
            assemblyName: AssemblyName,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: nullableContextOptions),
            references: PlatformReferences.Value);

    /// <summary>
    /// <paramref name="compilation"/> with <paramref name="syntaxTrees"/> added, and with the
    /// implicit usings they lack as global usings (spec § 12).
    /// </summary>
    public static CSharpCompilation WithTrees(
        CSharpCompilation compilation,
        IEnumerable<SyntaxTree> syntaxTrees)
    {
        List<SyntaxTree> trees
            =
            [
                ..syntaxTrees,
            ];

        if (ImplicitUsings.TreeFor(
            trees) is { } implicitUsings)
        {
            trees
                .Add(
                    implicitUsings);
        }

        return compilation
            .AddSyntaxTrees(
                trees);
    }

    private static ImmutableArray<MetadataReference> LoadPlatformReferences()
    {
        var paths
            = Loading.FrameworkReferences.HostBclRefAssemblies(
                out _);

        if (paths.Count == 0)
        {
            // A NativeAOT binary on a machine without a .NET SDK: say so, rather than bind
            // nothing in silence.
            Console.Error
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

        return references.ToImmutable();
    }

    private static void AddReferenceIfReadable(
        string path,
        ImmutableArray<MetadataReference>.Builder references)
    {
        if (!File.Exists(
            path))
        {
            return;
        }

        references
            .Add(
                Loading.MetadataReferenceCache.Get(
                    path));
    }
}
