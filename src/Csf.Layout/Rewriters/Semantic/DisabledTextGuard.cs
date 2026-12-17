using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Guards symbol removals against references hidden in inactive <c>#if</c> branches.
/// </summary>
/// <remarks>
/// csf parses one preprocessor configuration, so a reference inside a disabled branch is
/// <see cref="SyntaxKind.DisabledTextTrivia"/>, invisible to the syntax walk; a rewriter that
/// removed the symbol would break the build under the symbol set that activates the branch.
/// The disabled text is matched as raw text, so a name that appears only in a comment or string
/// there also suppresses the edit: a missed edit is harmless, the converse is the build break.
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
    /// Returns true when the disabled text contains any identifier. The unused-using removal
    /// uses it as a file-level veto: any identifier in a disabled branch could be a type a
    /// using imports, and a type's name need not match its namespace.
    /// </summary>
    public bool ContainsAnyIdentifier()
    {
        foreach (var character in _disabledText)
        {
            if (IsIdentifierStartChar(
                character))
            {
                return true;
            }
        }

        return false;
    }

    // A digit-led run is a number, not an identifier, so only a letter or `_` proves one.
    private static bool IsIdentifierStartChar(
        char character)
        => char
            .IsLetter(
                character)
            || character == '_';

    /// <summary>
    /// Collects every disabled-branch text fragment under <paramref name="root"/>;
    /// <see cref="None"/> when there is none.
    /// </summary>
    public static DisabledTextGuard ForNode(
        SyntaxNode root)
        => Of(
            AppendDisabledText(
                root,
                null));

    /// <summary>
    /// Collects the disabled-branch text of every tree in <paramref name="syntaxTrees"/>,
    /// because a private member of a partial type can be named in an inactive branch of another
    /// file; <see cref="None"/> when there is none. Only a tree with a directive is walked.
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

            if (root
                .ContainsDirectives)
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
                    trivia
                        .ToString())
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
                stringBuilder
                    .ToString());

    /// <summary>
    /// Returns true when <paramref name="name"/> appears as a whole-word identifier in any
    /// disabled branch, a possible hidden reference.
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
            if (IsWholeWordAt(
                index,
                name
                    .Length))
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
                && IsIdentifierChar(
                    text[index]))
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
