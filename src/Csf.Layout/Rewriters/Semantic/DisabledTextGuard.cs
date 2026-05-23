using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Guards identifier renames against references hidden in inactive
/// <c>#if</c>/<c>#else</c>/<c>#elif</c> branches. csf parses ONE preprocessor
/// configuration, so a reference inside a disabled branch is
/// <see cref="SyntaxKind.DisabledTextTrivia"/> — invisible to the syntax walk. A
/// per-file rename rewriter (<see cref="BoolPrefixRewriter"/>,
/// <see cref="AsyncSuffixRewriter"/>, <see cref="RenameLocalsRewriter"/>) would rename
/// the declaration and its visible references but leave the hidden one, so the build
/// breaks under the symbol set that activates that branch — CS0103 (Serilog
/// <c>SecondaryLoggerSink</c>'s <c>_attemptDispose</c>, <c>MessageTemplateTextFormatter</c>'s
/// <c>pt</c>). A symbol whose name appears in disabled text is left unrenamed.
/// </summary>
/// <remarks>
/// The disabled text is matched as raw text, so a name appearing only in a comment or
/// string literal within a disabled branch also suppresses the rename. That is a
/// false-positive (a missed rename), which is harmless; the converse — renaming when a
/// hidden reference exists — is the build break this guards against.
/// </remarks>
internal sealed class DisabledTextGuard
{
    public static readonly DisabledTextGuard None
        = new(
            string.Empty);

    private readonly string _disabledText;

    private DisabledTextGuard(
        string disabledText)
        => _disabledText = disabledText;

    /// <summary>
    /// Collects every disabled-branch text fragment under <paramref name="root"/>.
    /// Returns <see cref="None"/> when the node carries no disabled text (the common
    /// case — a file with no conditional compilation), so the guard is a no-op.
    /// </summary>
    public static DisabledTextGuard ForNode(
        SyntaxNode root)
    {
        StringBuilder? stringBuilder
            = null;

        foreach (SyntaxTrivia trivia in root.DescendantTrivia())
        {
            if (!trivia
                .IsKind(
                    SyntaxKind.DisabledTextTrivia))
            {
                continue;
            }

            stringBuilder
                ??= new StringBuilder();

            stringBuilder
                .Append(
                    trivia
                        .ToString())
                .Append(
                    '\n');
        }

        return stringBuilder is null
            ? None
            : new DisabledTextGuard(
                stringBuilder
                    .ToString());
    }

    /// <summary>
    /// True when <paramref name="name"/> appears as a whole-word identifier in any
    /// disabled branch — a possible hidden reference, so renaming it is unsafe.
    /// </summary>
    public bool MightReference(
        string name)
    {
        if (_disabledText.Length == 0)
        {
            return false;
        }

        var index
            = _disabledText
                .IndexOf(
                    name,
                    System
                        .StringComparison
                        .Ordinal);

        while (index >= 0)
        {
            if (IsWholeWordAt(index, name.Length))
            {
                return true;
            }

            index
                = _disabledText
                    .IndexOf(
                        name,
                        index + 1,
                        System
                            .StringComparison
                            .Ordinal);
        }

        return false;
    }

    private bool IsWholeWordAt(
        int index,
        int length)
    {
        var leftIsBoundary
            = index == 0
                || !IsIdentifierChar(
                    _disabledText[index - 1]);

        var endIndex
            = index + length;

        var rightIsBoundary
            = endIndex >= _disabledText.Length
                || !IsIdentifierChar(
                    _disabledText[endIndex]);

        return leftIsBoundary && rightIsBoundary;
    }

    private static bool IsIdentifierChar(
        char character)
        => char.IsLetterOrDigit(
            character)
            || character == '_';
}
