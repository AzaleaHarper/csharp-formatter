using Csf.Domain;
using Csf.Razor;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

public sealed partial class FormatRunner
{
    // A view is formatted without its project, which may compile it with an older C# than any of
    // these needs, so none of them is written into it.
    private static LanguageGates NoNewerLanguageFeature
        => default;

    /// <summary>
    /// Formats a compilation unit made of a view's C#: the rewrites that need only the syntax
    /// and csf's layout, two columns a level, <paramref name="maxLineLength"/> wide.
    /// <paramref name="layoutOnly"/> leaves the rewrites out.
    /// </summary>
    internal static (string Formatted, CompilationUnitSyntax Root) FormatViewPiece(
        int maxLineLength,
        CsfOptions options,
        string source,
        IReadOnlySet<string> valueNames,
        bool layoutOnly)
    {
        var parseErrors
            = MalformedTreeDiagnostics.In(
                CSharpSyntaxTree.ParseText(source));

        if (parseErrors.Count > 0)
        {
            throw new UnreadableViewException(parseErrors[0].ToString());
        }

        PassInputs inputs
            = new(
                BranchConfigurations: [],
                CsfOptions: options,
                DefaultParseOptions: null,
                ExtraTfmModels: [],
                FileHasDeadMemberCandidates: false,
                LanguageGates: NoNewerLanguageFeature,
                LayoutOnly: layoutOnly,
                MaxLineLength: maxLineLength,
                MemberReorderAllowed: options.ReorderMembers,
                Path: "",
                ProjectHasApproximateTfmReferences: false,
                SemanticModelNeeded: false,
                ViewValueNames: valueNames,
                CancellationToken: default);

        var output
            = RunToFixedPoint(
                branchPass: false,
                inputs: inputs,
                parseOptions: null,
                startText: source);

        if (output.Failure is { } failure)
        {
            throw new UnreadableViewException(failure.Reason);
        }

        if (!output.ReachedFixedPoint)
        {
            throw new UnreadableViewException("the C# does not settle");
        }

        // The tree of the text itself: positions in it are positions in the text.
        var tree
            = CSharpSyntaxTree.ParseText(output.Formatted);

        return (output.Formatted,
                (CompilationUnitSyntax)tree.GetRoot());
    }
}
