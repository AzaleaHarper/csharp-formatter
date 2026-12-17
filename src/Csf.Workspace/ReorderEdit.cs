using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>One list the parameter reorder rewrote in one parse of a file (#308).</summary>
/// <param name="Span">The list as written: its full span in the file.</param>
/// <param name="FamilyKey">The family whose new order it follows.</param>
/// <param name="Text">
/// The list reordered with the code inside it as written: what another parse of the file must
/// agree with, so that a call inside it two parses bind apart is told apart from its order.
/// </param>
/// <param name="Elements">Where the code of each of its elements starts in <paramref name="Text"/>.</param>
internal sealed record ReorderEdit(
    TextSpan Span,
    string FamilyKey,
    string Text,
    IReadOnlyList<MovedElement> Elements);

/// <summary>
/// An element of a reordered list: its code as written, and where that code starts in the
/// list's new text. The reorder moves the code from the element's first token to its last as
/// it is: it gives the element the trivia of its new slot, and may name it (<c>amount: 3</c>).
/// </summary>
/// <param name="Written">The element's span in the file, from its first token to its last.</param>
/// <param name="NewStart">Where its first token starts in the list's new text.</param>
internal readonly record struct MovedElement(
    TextSpan Written,
    int NewStart);

/// <summary>
/// Composes a file's changes from the lists each parse of it reordered (#308): a list reordered
/// as written, with the lists inside it composed alike and placed where their element moved.
/// A list one parse compiles can sit in a list every parse reorders (a call in an <c>#if</c>
/// branch of a lambda passed as an argument), so no parse's text of the outer list is whole.
/// </summary>
internal static class ReorderEdits
{
    /// <summary>The file's changes, one per list no other list holds, in order.</summary>
    /// <exception cref="ReorderConflictException">
    /// Two lists overlap without one holding the other, two parses reorder one list apart, or a
    /// list is not where the elements of the list holding it put it.
    /// </exception>
    public static List<TextChange> Compose(
        string filePath,
        SourceText sourceText,
        IEnumerable<IReadOnlyList<ReorderEdit>> parses)
        => new Composition(
            filePath,
            parses,
            sourceText)
            .Changes();

    private sealed class Composition
    {
        // Per list, the edit of each parse that reordered it.
        private readonly Dictionary<
            TextSpan,
            List<(int Parse, ReorderEdit Edit)>>
                _editsBySpan
                    = new();

        private readonly string _filePath;

        // Per list, the lists it holds that no list inside it holds.
        private readonly Dictionary<TextSpan, List<TextSpan>> _inner
            = new();

        private readonly List<TextSpan> _outermost
            = new();

        private readonly SourceText _sourceText;

        public Composition(
            string filePath,
            IEnumerable<IReadOnlyList<ReorderEdit>> parses,
            SourceText sourceText)
        {
            _filePath
                = filePath;

            _sourceText
                = sourceText;

            foreach (var (edits, parse) in parses
                .Select(
                    (edits, parse) => (
                        edits,
                        parse)))
            {
                foreach (var edit in edits)
                {
                    if (!_editsBySpan
                        .TryGetValue(
                            edit
                                .Span,
                            out var entries))
                    {
                        _editsBySpan[edit.Span]
                            = entries = new();
                    }

                    entries
                        .Add(
                            (
                                parse,
                                edit));
                }
            }

            Nest();
        }

        public List<TextChange> Changes()
            => _outermost
                .Select(
                    span => new TextChange(
                        span,
                        Composed(
                            span)))
                .ToList();

        private string Composed(
            TextSpan span)
        {
            var text
                = _editsBySpan[span][0]
                    .Edit
                    .Text;

            if (_editsBySpan[span]
                .Any(
                    entry => !string
                        .Equals(
                            entry
                                .Edit
                                .Text,
                            text,
                            StringComparison.Ordinal)))
            {
                throw new ReorderConflictException(
                    $"two parses of {_filePath} reorder the list at {span} apart");
            }

            var changes
                = _inner[span]
                    .Select(
                        inner => Placed(
                            span,
                            text,
                            inner))
                    .OrderBy(
                        change => change
                            .Span
                            .Start)
                    .ToList();

            if (changes
                .Zip(
                    changes
                        .Skip(
                            1))
                .Any(
                    pair => pair
                        .First
                        .Span
                        .OverlapsWith(
                            pair
                                .Second
                                .Span)))
            {
                throw new ReorderConflictException(
                    $"the lists inside the reordered list at {span} in {_filePath} land on each other");
            }

            return SourceText
                .From(
                    text)
                .WithChanges(
                    changes)
                .ToString();
        }

        // The inner list's change in its holder's new text, placed through the element that
        // holds it.
        private TextChange Placed(
            TextSpan holder,
            string holderText,
            TextSpan inner)
        {
            var element
                = ElementHolding(
                    holder,
                    inner)
                    ?? throw new ReorderConflictException(
                        $"the reordered list at {inner} in {_filePath} lies outside the elements of the list at {holder}");

            TextSpan placed
                = new(
                    element.NewStart + inner.Start
                        - element
                            .Written
                            .Start,
                    inner
                        .Length);

            if (placed.End > holderText.Length
                || !string
                    .Equals(
                        holderText
                            .Substring(
                                placed
                                    .Start,
                                placed
                                    .Length),
                        _sourceText
                            .ToString(
                                inner),
                        StringComparison.Ordinal))
            {
                throw new ReorderConflictException(
                    $"the reordered list at {inner} in {_filePath} is not where its element moved");
            }

            return new TextChange(
                placed,
                Composed(
                    inner));
        }

        // The element of the holder that holds the inner list, in a parse that reordered both:
        // there the inner list is code inside one element.
        private MovedElement? ElementHolding(
            TextSpan holder,
            TextSpan inner)
        {
            foreach (var (parse, _) in _editsBySpan[inner])
            {
                foreach (var element in _editsBySpan[holder]
                    .Where(
                        entry => entry.Parse == parse)
                    .SelectMany(
                        entry => entry
                            .Edit
                            .Elements))
                {
                    if (element
                        .Written
                        .Contains(
                            inner))
                    {
                        return element;
                    }
                }
            }

            return null;
        }

        // Files each list under the innermost list holding it.
        private void Nest()
        {
            Stack<TextSpan> holders
                = new();

            foreach (var span in _editsBySpan
                .Keys
                .OrderBy(
                    span => span
                        .Start)
                .ThenByDescending(
                    span => span
                        .Length))
            {
                while (holders
                    .TryPeek(
                        out var holder)
                    && !holder
                        .Contains(
                            span))
                {
                    if (holder
                        .OverlapsWith(
                            span))
                    {
                        throw new ReorderConflictException(
                            $"the reordered lists at {holder} and {span} in {_filePath} overlap");
                    }

                    holders
                        .Pop();
                }

                _inner[span]
                    = new();

                if (holders
                    .TryPeek(
                        out var parent))
                {
                    _inner[parent]
                        .Add(
                            span);
                }
                else
                {
                    _outermost
                        .Add(
                            span);
                }

                holders
                    .Push(
                        span);
            }
        }
    }
}
