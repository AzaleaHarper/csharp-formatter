using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using CSharpNode = Microsoft.CodeAnalysis.SyntaxNode;

namespace Csf.Razor;

/// <summary>
/// Follows the page through a block of C#: what may have been written last where each run of
/// markup starts and behind the block, on every way through. A function runs where it is called,
/// so what stands in front of its markup is not known, and C# that may write to the page itself
/// counts as an output.
/// </summary>
internal sealed class ViewFlow
{
    /// <summary>
    /// The deepest nest of loops that is followed: each takes a few rounds of the one in it. In
    /// a deeper one the C# has to stay as it is written.
    /// </summary>
    public const int MaxLoops
        = 6;

    private List<PageState> _breaks
        = [];

    private readonly string? _foreign;

    private readonly StreamItem _item;

    // The number of each place that writes.
    private readonly Dictionary<int, int> _numbers
        = [];

    private readonly string? _open;

    private readonly ImmutableArray<Entry>[] _runs;

    private readonly ImmutableSortedDictionary<int, PageState>.Builder _writes
        = ImmutableSortedDictionary.CreateBuilder<int, PageState>();

    public ViewFlow(
        StreamItem item,
        PageState start)
    {
        _item
            = item;

        _foreign
            = start.Foreign;

        _open
            = start.Open;

        _runs
            = new ImmutableArray<Entry>[item.Runs.Length];

        End
            = start;

        if (item.PieceKind != PieceKind.Members)
        {
            var body
                = SyntaxFactory.ParseStatement($"{{{item.Code}\n}}");

            // A jump to a label may skip or repeat anything.
            IsFollowed
                = !body.ContainsDiagnostics
                && !body
                    .DescendantNodes()
                    .Any(
                        static node => node is GotoStatementSyntax
                            or LabeledStatementSyntax
                            || IsLoop(node)
                                && node
                                    .Ancestors()
                                    .Count(IsLoop)
                                    >= MaxLoops);

            if (IsFollowed)
            {
                End
                    = Read(
                        body,
                        start)
                    ?? Unknown(_runs.Length);
            }
        }

        for (var index = 0;
             index < _runs.Length;
             index++)
        {
            if (!_runs[index].IsDefault)
            {
                continue;
            }

            var behind
                = ReadRun(
                    index,
                    Unknown(index));

            // Who calls it is not followed: what it leaves open may be open from here on.
            if (End.Open is null && behind.Open is not null)
            {
                End
                    = End with
                    {
                        MayBeClosed = true,
                        Open = behind.Open,
                    };
            }
        }
    }

    public PageState End { get; }

    /// <summary>Whether every way through is known.</summary>
    public bool IsFollowed { get; }
        = true;

    public ImmutableArray<ImmutableArray<Entry>> Runs
        =>
        [
            .._runs,
        ];

    public ImmutableSortedDictionary<int, PageState> Writes
        => _writes.ToImmutable();

    private static bool IsLoop(
        CSharpNode node)
        => node is ForStatementSyntax
        or CommonForEachStatementSyntax
        or WhileStatementSyntax
        or DoStatementSyntax;

    private PageState? Read(
        IEnumerable<StatementSyntax> statements,
        PageState? state)
    {
        foreach (var statement in statements)
        {
            // What follows a `break` runs on no way, but is laid out like the rest.
            state
                = Read(
                    statement,
                    state
                        ?? Unknown(_runs.Length));
        }

        return state;
    }

    private PageState? Read(
        StatementSyntax statement,
        PageState state)
    {
        switch (statement)
        {
            case BlockSyntax block:
            {
                return Read(
                    block.Statements,
                    state);
            }
            case IfStatementSyntax branch:
            {
                state
                    = Behind(
                        branch.Condition,
                        state);

                return Either(
                    Read(
                        branch.Statement,
                        state),
                    branch.Else is null
                        ? state
                        : Read(
                            branch
                                .Else
                                .Statement,
                            state));
            }
            case ForStatementSyntax
                or CommonForEachStatementSyntax
                or WhileStatementSyntax
                or DoStatementSyntax:
            {
                return ReadLoop(
                    statement,
                    state);
            }
            case SwitchStatementSyntax choice:
            {
                return ReadSwitch(
                    choice,
                    Behind(
                        choice.Expression,
                        state));
            }
            case UsingStatementSyntax resource:
            {
                return ReadUsing(
                    resource,
                    state);
            }
            case TryStatementSyntax attempt:
            {
                return ReadTry(
                    attempt,
                    state);
            }
            case LockStatementSyntax
                or FixedStatementSyntax
                or CheckedStatementSyntax
                or UnsafeStatementSyntax:
            {
                return Read(
                    statement
                        .ChildNodes()
                        .OfType<StatementSyntax>(),
                    state);
            }
            case BreakStatementSyntax or ContinueStatementSyntax:
            {
                _breaks.Add(state);

                return null;
            }
            case ReturnStatementSyntax or ThrowStatementSyntax:
            {
                _
                    = Behind(
                        statement,
                        state);

                return null;
            }
            case LocalFunctionStatementSyntax:
            {
                return state;
            }
            case ExpressionStatementSyntax
                when CodeText.Next(
                    statement.ToString(),
                    0) is
                {
                    Kind: CodeTextKind.Markup,
                    Span.Start: 0,
                } standIn:
            {
                return ReadRun(
                    standIn.Index,
                    state);
            }
            default:
            {
                return Behind(
                    statement,
                    state);
            }
        }
    }

    private PageState? ReadLoop(
        StatementSyntax loop,
        PageState state)
    {
        var body
            = loop
                .ChildNodes()
                .OfType<StatementSyntax>()
                .Last();

        foreach (var part in loop
            .ChildNodes()
            .Where(
                node => node != body))
        {
            state
                = Behind(
                    part,
                    state);
        }

        var outerBreaks
            = _breaks;

        while (true)
        {
            _breaks
                = [];

            var behind
                = Read(
                    body,
                    state);

            behind
                = _breaks.Aggregate(
                    behind,
                    Either);

            var next
                = Either(
                    state,
                    behind)!;

            if (next.IsTheSameAs(state))
            {
                break;
            }

            state
                = next;
        }

        _breaks
            = outerBreaks;

        return state;
    }

    private PageState Behind(
        CSharpNode code,
        PageState state)
        => MayWrite(code)
        ? Written(
            code: code,
            isForm: false,
            state: state)
        : state;

    // Any call may write that has no use for what it gives back (`Html.RenderPartial(...);`),
    // names nobody to do it (`WriteLiteral("$")`, a function of the view), or gets the writer.
    private static bool MayWrite(
        CSharpNode code)
        => code
            .DescendantNodesAndSelf(
                static node => node is not (AnonymousFunctionExpressionSyntax
                    or LocalFunctionStatementSyntax))
            .Any(
                static node => node switch
                {
                    IdentifierNameSyntax name => name
                        .Identifier
                        .ValueText is "Output" or "Writer",
                    InvocationExpressionSyntax call => call.Expression switch
                    {
                        IdentifierNameSyntax name => name
                            .Identifier
                            .ValueText
                            != "nameof",
                        MemberAccessExpressionSyntax member => member
                            .Expression is ThisExpressionSyntax
                            or BaseExpressionSyntax
                            || IsUseless(call),
                        MemberBindingExpressionSyntax => IsUseless(call),
                        _ => true,
                    },
                    _ => false,
                });

    private static bool IsUseless(
        CSharpNode call)
    {
        var parent
            = call.Parent;

        while (parent is AwaitExpressionSyntax
            or ParenthesizedExpressionSyntax
            or ConditionalAccessExpressionSyntax
            or PostfixUnaryExpressionSyntax)
        {
            parent
                = parent.Parent;
        }

        return parent is ExpressionStatementSyntax or ForStatementSyntax
            || parent is AssignmentExpressionSyntax
            {
                Left: IdentifierNameSyntax
                {
                    Identifier.ValueText: "_",
                },
            };
    }

    private PageState? ReadSwitch(
        SwitchStatementSyntax choice,
        PageState state)
    {
        var outerBreaks
            = _breaks;

        _breaks
            = [];

        PageState? behind
            = choice
                .Sections
                .Any(
                    static section => section
                        .Labels
                        .Any(static label => label is DefaultSwitchLabelSyntax))
            ? null
            : state;

        foreach (var section in choice.Sections)
        {
            behind
                = Either(
                    behind,
                    Read(
                        section.Statements,
                        state));
        }

        var breaks
            = _breaks;

        _breaks
            = outerBreaks;

        // A `continue` in it belongs to the loop around it.
        _breaks.AddRange(breaks);

        return breaks.Aggregate(
            behind,
            Either);
    }

    // `@using (Html.BeginForm())` writes a form around its body.
    private PageState? ReadUsing(
        UsingStatementSyntax resource,
        PageState state)
    {
        var opened
            = (CSharpNode?)resource.Declaration ?? resource.Expression!;

        var isForm
            = opened
                .DescendantNodesAndSelf()
                .OfType<InvocationExpressionSyntax>()
                .FirstOrDefault()
                ?.Expression is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax
                {
                    Identifier.ValueText: "Html",
                },
                Name.Identifier.ValueText: "BeginForm" or "BeginRouteForm",
            };

        var mayWrite
            = !isForm
            && opened
                .DescendantNodesAndSelf()
                .Any(
                    static node => node is InvocationExpressionSyntax
                        or BaseObjectCreationExpressionSyntax);

        if (isForm || mayWrite)
        {
            state
                = Written(
                    opened,
                    isForm,
                    state);
        }

        var end
            = Read(
                resource.Statement,
                state);

        return end is null
            || !isForm && !mayWrite
            ? end
            : Written(
                resource,
                isForm,
                end);
    }

    private PageState Written(
        CSharpNode code,
        bool isForm,
        PageState state)
    {
        // Where it starts tells one from another, and where it is a second one its end.
        var place
            = 2 * code.SpanStart
            + (code is UsingStatementSyntax
                ? 1
                : 0);

        if (!_numbers.TryGetValue(
            place,
            out var number))
        {
            number
                = NumberOf(code);

            _numbers.Add(
                place,
                number);
        }

        _writes[number]
            = state;

        var written
            = PageState.Behind(
                _item.Id,
                number,
                ViewLexer.OpenBehind(
                    code.ToString(),
                    state.Open),
                isForm) with
            {
                Foreign = state.Foreign,
                MayBeClosed = state.MayBeClosed,
            };

        // C# that may write need not.
        return isForm
            ? written
            : state.With(written);
    }

    // Made of the C# itself, since csf may move it: the sections of a `switch` are sorted.
    private int NumberOf(
        CSharpNode code)
    {
        var number
            = 0;

        foreach (var token in code.DescendantTokens())
        {
            foreach (var character in token.Text)
            {
                number
                    = unchecked(number * 31
                        + character)
                    & 0x3FFFFFFF;
            }
        }

        while (_numbers.ContainsValue(number))
        {
            number++;
        }

        return number;
    }

    private PageState? ReadTry(
        TryStatementSyntax attempt,
        PageState state)
    {
        var behind
            = Read(
                attempt.Block,
                state);

        foreach (var clause in attempt.Catches)
        {
            behind
                = Either(
                    behind,
                    Read(
                        clause.Block,
                        Unknown(_runs.Length)));
        }

        return attempt.Finally is null
            ? behind
            : Read(
                attempt
                    .Finally
                    .Block,
                behind
                    ?? Unknown(_runs.Length));
    }

    // Null where the way ends: behind a `return` or a `break`.
    private static PageState? Either(
        PageState? one,
        PageState? other)
        => one is null
        ? other
        : other is null
            ? one
            : one.With(other);

    private PageState Unknown(
        int number)
        => PageState.Behind(
            _item.Id,
            LastOutput.Start
                - 1
                - number,
            _open) with
        {
            Foreign = _foreign,
        };

    private PageState ReadRun(
        int index,
        PageState state)
    {
        var (entries,
             end)
            = ViewLexer.Read(
                _item.Runs[index],
                state);

        _runs[index]
            = entries;

        return end;
    }
}
