using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <content>Mocking callbacks that read a call's arguments by index, near which no call is rewritten.</content>
internal sealed partial class ReorderPlanner
{
    // Mocking-library methods that read a mocked call's argument by index (NSubstitute's
    // CallInfo.ArgAt<T>(int), FakeItEasy's GetArgument<T>(int)). The index is the mocked
    // member's slot order, which no call-site rewrite follows, so a candidate call near one
    // would build clean and corrupt at runtime. Element-access reads (`ci[0]`,
    // `call.Arguments[0]`) are IsPositionalElementAccess's. Matched case-insensitively:
    // over-blocking a mock-heavy file costs a reorder, under-blocking corrupts.
    private static readonly HashSet<string> PositionalAccessorNames
        = new(StringComparer.OrdinalIgnoreCase)
        {
            "ArgAt",
            "GetArgument",
        };

    // The one decision for a resolved invocation, object creation or element access.
    private void ApprovedUnlessPositionalAccessorNearby(
        SyntaxNode callSite,
        ISymbol resolvedSymbol)
    {
        if (!HasPositionalAccessorNearby(callSite))
        {
            return;
        }

        BlockIfCandidate(resolvedSymbol);
    }

    // Syntactic and scoped to one statement, so a resolved candidate call pays a small walk.
    private static bool HasPositionalAccessorNearby(
        SyntaxNode callSite)
        => PositionalAccessorScopeOf(callSite)
            .DescendantNodes()
            .Any(IsPositionalAccessorOnCallbackParameter);

    // The statement (or initializer or expression body) enclosing the outermost anonymous
    // function around the call: past every lambda, so that an accessor in a sibling lambda
    // of the setup the call is chained into (`mock.M(…).Returns(x => …ArgAt…)`) is seen.
    // A setup split over two statements and an accessor wrapped in a helper are out of
    // reach without dataflow, and accepted.
    private static SyntaxNode PositionalAccessorScopeOf(
        SyntaxNode callSite)
    {
        var origin
            = OutermostCallbackOrigin(callSite);

        if (origin
            .FirstAncestorOrSelf<StatementSyntax>() is { } enclosingStatement)
        {
            return enclosingStatement;
        }

        if (origin
            .FirstAncestorOrSelf<ArrowExpressionClauseSyntax>() is { } arrowExpressionClause)
        {
            return arrowExpressionClause;
        }

        if (origin
            .FirstAncestorOrSelf<EqualsValueClauseSyntax>() is { } equalsValueClause)
        {
            return equalsValueClause;
        }

        return origin;
    }

    private static SyntaxNode OutermostCallbackOrigin(
        SyntaxNode callSite)
        => callSite
            .Ancestors()
            .OfType<AnonymousFunctionExpressionSyntax>()
            .LastOrDefault()
        ?? callSite;

    // `x.ArgAt<int>(0)`, `call.GetArgument<int>(0)`, or an element access on the parameter
    // or one hop off it (`ci[0]`, `call.Arguments[0]`, `ci.Args()[0]`).
    private static bool IsPositionalAccessorOnCallbackParameter(
        SyntaxNode node)
        => node switch
        {
            InvocationExpressionSyntax invocation => IsPositionalAccessorInvocation(
                invocation),
            ElementAccessExpressionSyntax elementAccess => IsPositionalElementAccess(
                elementAccess),
            _ => false,
        };

    private static bool IsPositionalAccessorInvocation(
        InvocationExpressionSyntax invocation)
    {
        if (invocation
            .Expression is not MemberAccessExpressionSyntax memberAccess)
        {
            return false;
        }

        if (!PositionalAccessorNames.Contains(
            memberAccess
                .Name
                .Identifier
                .ValueText))
        {
            return false;
        }

        return IsCallbackParameterReceiver(memberAccess.Expression);
    }

    // One hop at most (`call.Arguments[0]`, `ci.Args()[0]`), so `ci.Args().ToArray()[0]`,
    // `call.Arguments.Get<T>(0)` (a `Get` in PositionalAccessorNames would block every
    // `x.Get(0)`) and `ci.Args().ElementAt(0)` are accepted.
    private static bool IsPositionalElementAccess(
        ElementAccessExpressionSyntax elementAccess)
    {
        var receiver
            = PositionalAccessorReceiver(elementAccess.Expression);

        if (IsCallbackParameterReceiver(receiver))
        {
            return true;
        }

        return OneHopReceiver(receiver) is { } oneHopReceiver
            && IsCallbackParameterReceiver(oneHopReceiver);
    }

    // A conditional-access receiver (`ci?.ArgAt…`, `ci?[0]`) parses as a binding expression,
    // not these shapes, and is accepted: rare on a CallInfo.
    private static bool IsCallbackParameterReceiver(
        ExpressionSyntax receiver)
        => receiver is IdentifierNameSyntax identifier
        && NamesAnEnclosingCallbackParameter(identifier);

    // The syntactic stand-in for "the callback's CallInfo parameter": the veto never binds,
    // so that it stays cheap and fires on the shape rather than a library's types.
    private static bool NamesAnEnclosingCallbackParameter(
        IdentifierNameSyntax identifier)
    {
        var name
            = identifier
                .Identifier
                .ValueText;

        return identifier
            .Ancestors()
            .Any(
                ancestor => DeclaresParameterNamed(
                    name,
                    ancestor));
    }

    // A named method or local function passed as the callback (`Returns(Forward)`) reads
    // the CallInfo off an ordinary parameter, so those count with anonymous functions.
    private static bool DeclaresParameterNamed(
        string name,
        SyntaxNode node)
        => node switch
        {
            AnonymousFunctionExpressionSyntax anonymousFunction => DeclaresParameterNamed(
                anonymousFunction,
                name),
            BaseMethodDeclarationSyntax baseMethodDeclaration => DeclaresParameterNamed(
                name,
                baseMethodDeclaration.ParameterList),
            LocalFunctionStatementSyntax localFunction => DeclaresParameterNamed(
                name,
                localFunction.ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        AnonymousFunctionExpressionSyntax anonymousFunction,
        string name)
        => anonymousFunction switch
        {
            SimpleLambdaExpressionSyntax simpleLambda => simpleLambda
                .Parameter
                .Identifier
                .ValueText
                == name,
            ParenthesizedLambdaExpressionSyntax parenthesizedLambda => DeclaresParameterNamed(
                name,
                parenthesizedLambda.ParameterList),
            AnonymousMethodExpressionSyntax anonymousMethod => DeclaresParameterNamed(
                name,
                anonymousMethod.ParameterList),
            _ => false,
        };

    private static bool DeclaresParameterNamed(
        string name,
        ParameterListSyntax? parameterList)
        => parameterList
            ?.Parameters
            .Any(
                parameter => parameter
                    .Identifier
                    .ValueText
                    == name)
        ?? false;

    // `call` from `call.Arguments`, `ci` from `ci.Args()`; null for any other shape.
    private static ExpressionSyntax? OneHopReceiver(
        ExpressionSyntax expression)
        => expression switch
        {
            MemberAccessExpressionSyntax memberAccess => PositionalAccessorReceiver(
                memberAccess.Expression),
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax memberAccess,
            } => PositionalAccessorReceiver(memberAccess.Expression),
            _ => null,
        };

    // `ci` from `(ci)` or `((CallInfo)ci)`.
    private static ExpressionSyntax PositionalAccessorReceiver(
        ExpressionSyntax receiver)
        => receiver switch
        {
            ParenthesizedExpressionSyntax parenthesized => PositionalAccessorReceiver(
                parenthesized.Expression),
            CastExpressionSyntax cast => PositionalAccessorReceiver(
                cast.Expression),
            _ => receiver,
        };
}
