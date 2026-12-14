using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Guards symbol edits against references hidden in inactive
/// <c>#if</c>/<c>#else</c>/<c>#elif</c> branches. csf parses ONE preprocessor
/// configuration, so a reference inside a disabled branch is
/// <see cref="SyntaxKind.DisabledTextTrivia"/> — invisible to the syntax walk. A
/// per-file rewriter that removes a symbol (<see cref="UnusedPrivateMemberRewriter"/>,
/// <see cref="UnusedUsingRewriter"/>) would see only the visible references and miss the
/// hidden one, so the build breaks under the symbol set that activates that branch —
/// CS0103 (Serilog <c>SecondaryLoggerSink</c>'s <c>_attemptDispose</c>,
/// <c>MessageTemplateTextFormatter</c>'s <c>pt</c>). A symbol whose name appears in
/// disabled text is left untouched.
/// </summary>
/// <remarks>
/// The disabled text is matched as raw text, so a name appearing only in a comment or
/// string literal within a disabled branch also suppresses the edit. That is a
/// false-positive (a missed edit), which is harmless; the converse — editing when a
/// hidden reference exists — is the build break this guards against.
/// </remarks>
internal sealed class DisabledTextGuard
{
    public static readonly DisabledTextGuard None
        = new(
            string.Empty);

    private readonly string _disabledText;

    // The maximal runs of identifier characters in the disabled text: a name made of such
    // characters appears there as a whole word exactly when it is one of them, so a lookup
    // costs one hash however long the text (a compilation's text is checked once per member).
    private readonly HashSet<string> _words;

    private DisabledTextGuard(
        string disabledText)
    {
        _disabledText
            = disabledText;

        _words
            = WordsOf(
                disabledText);
    }

    /// <summary>
    /// True when the disabled text contains ANY identifier — a maximal run that starts
    /// with a letter or <c>_</c> and continues with letters, digits or <c>_</c>. Used by
    /// the unused-using removal as a conservative file-level veto: any identifier in a
    /// disabled branch could be the TYPE a using imports (whose name need not match the
    /// namespace), so removing CS8019 usings is unsafe whenever this is true.
    /// <see cref="None"/> has empty text, so this returns <see langword="false"/>. Scans
    /// the string once.
    /// </summary>
    public bool ContainsAnyIdentifier()
    {
        foreach (var character in _disabledText)
        {
            if (IsIdentifierStartChar(character))
            {
                return true;
            }
        }

        return false;
    }

    // An identifier may START with a letter or `_`, but not a digit (a digit-led run is a
    // number, not an identifier). Detecting any start char is enough to prove the disabled
    // text contains at least one identifier, since every identifier opens with one.
    private static bool IsIdentifierStartChar(
        char character)
        => char
            .IsLetter(
                character)
            || character == '_';

    /// <summary>
    /// Collects every disabled-branch text fragment under <paramref name="root"/>.
    /// Returns <see cref="None"/> when the node carries no disabled text (the common
    /// case — a file with no conditional compilation), so the guard is a no-op.
    /// </summary>
    public static DisabledTextGuard ForNode(
        SyntaxNode root)
        => Of(
            AppendDisabledText(
                root,
                null));

    /// <summary>
    /// Collects the disabled-branch text of every tree in <paramref name="syntaxTrees"/>: a
    /// private member of a partial type can be named in an inactive branch of another file of
    /// its type. Only a tree that holds a directive can hold disabled text, so the others are
    /// not walked. Returns <see cref="None"/> when no tree carries disabled text.
    /// </summary>
    public static DisabledTextGuard ForTrees(
        IEnumerable<SyntaxTree> syntaxTrees)
    {
        StringBuilder? stringBuilder
            = null;

        foreach (var syntaxTree in syntaxTrees)
        {
            var root
                = syntaxTree
                    .GetRoot();

            if (root.ContainsDirectives)
            {
                stringBuilder
                    = AppendDisabledText(
                        root,
                        stringBuilder);
            }
        }

        return Of(
            stringBuilder);
    }

    // Appends every disabled-branch text fragment under root, one per line; the builder is
    // created on the first fragment, so null comes back when there is none.
    private static StringBuilder? AppendDisabledText(
        SyntaxNode root,
        StringBuilder? stringBuilder)
    {
        foreach (SyntaxTrivia trivia in root
                .DescendantTrivia())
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
                    trivia.ToString())
                .Append(
                    '\n');
        }

        return stringBuilder;
    }

    private static DisabledTextGuard Of(
        StringBuilder? stringBuilder)
        => stringBuilder is null
            ? None
            : new DisabledTextGuard(
                stringBuilder.ToString());

    /// <summary>
    /// True when <paramref name="name"/> appears as a whole-word identifier in any
    /// disabled branch — a possible hidden reference, so renaming it is unsafe.
    /// </summary>
    public bool MightReference(
        string name)
        => name
            .All(
                IsIdentifierChar)
            ? _words
                .Contains(
                    name)
            : OccursAsAWholeWord(
                name);

    // The scan for a name holding a character the word set splits on (a combining mark, a
    // formatting character): each occurrence counts when no identifier character touches it.
    private bool OccursAsAWholeWord(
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

        return leftIsBoundary
            && rightIsBoundary;
    }

    private static bool IsIdentifierChar(
        char character)
        => char
            .IsLetterOrDigit(
                character)
            || character == '_';

    private static HashSet<string> WordsOf(
        string text)
    {
        HashSet<string> words
            = new(
                StringComparer.Ordinal);

        var start
            = -1;

        for (
            var index = 0;
            index <= text.Length;
            index++)
        {
            if (index < text.Length
                && IsIdentifierChar(text[index]))
            {
                if (start < 0)
                {
                    start
                        = index;
                }
            }
            else if (start >= 0)
            {
                words
                    .Add(
                        text
                            .Substring(
                                start,
                                index - start));

                start
                    = -1;
            }
        }

        return words;
    }
}
