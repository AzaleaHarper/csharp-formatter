using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites LINQ query syntax into method syntax: <c>from x in xs where p select f</c> becomes
/// <c>xs.Where(x =&gt; p).Select(x =&gt; f)</c> (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// Only the single-range-variable shape (a flat <c>where</c>/<c>orderby</c>/<c>select</c> chain)
/// converts. A <c>let</c>, a second <c>from</c>, a <c>join</c>, a <c>group … by</c> or an
/// <c>into</c> makes the compiler synthesise a transparent identifier whose fields the
/// method-syntax lambdas would have to reference, which the source range variable cannot
/// reproduce, so such a query stays as written.
/// </para>
/// <para>
/// Two more shapes stay because their chain would not compute what the query does: the
/// degenerate <c>from x in e select x</c> is <c>e.Select(x =&gt; x)</c>, a new sequence the
/// compiler does not elide, and a typed range variable <c>from int x in e</c> reads
/// <c>e.Cast&lt;int&gt;()</c>, which a chain built from <c>e</c> would lose. A clause that does
/// not bind to a query operator (the source does not implement the LINQ pattern) also keeps
/// the query, since the chain would not compile.
/// </para>
/// </remarks>
public sealed class LinqQueryToMethodRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public LinqQueryToMethodRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitQueryExpression(
        QueryExpressionSyntax node)
    {
        var queryExpressionSyntax
            = (QueryExpressionSyntax)base
                .VisitQueryExpression(
                    node)!;

        // Binding reads the original node: the model is bound to the pre-pass tree.
        if (!IsMechanicallyTranslatable(
            node))
        {
            return queryExpressionSyntax;
        }

        return BuildMethodChain(
            queryExpressionSyntax)
            .WithLeadingTrivia(
                queryExpressionSyntax
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                queryExpressionSyntax
                    .GetTrailingTrivia());
    }

    private bool IsMechanicallyTranslatable(
        QueryExpressionSyntax queryExpression)
    {
        var queryBodySyntax
            = queryExpression
                .Body;

        if (queryBodySyntax
                .Continuation is not null)
        {
            return false;
        }

        if (queryBodySyntax
                .SelectOrGroup is not SelectClauseSyntax selectClause)
        {
            return false;
        }

        // `from int x in e` reads `e.Cast<int>()`; a chain built from `e` would drop the cast.
        if (queryExpression
                .FromClause
                .Type is not null)
        {
            return false;
        }

        // `from x in e select x` is `e.Select(x => x)`, a new sequence and never `e` itself:
        // the compiler elides an identity select only after another clause.
        if (queryBodySyntax.Clauses.Count == 0
            && IsIdentityProjection(
                selectClause
                    .Expression,
                queryExpression
                    .FromClause
                    .Identifier))
        {
            return false;
        }

        if (!queryBodySyntax
            .Clauses
            .All(
                IsTranslatableClause))
        {
            return false;
        }

        if (CarriesUnconstrainedGenericDefault(
            queryExpression))
        {
            return false;
        }

        return BindsToQueryOperators(
            queryExpression);
    }

    private static bool IsTranslatableClause(
        QueryClauseSyntax clause)
        => clause is WhereClauseSyntax
            or OrderByClauseSyntax;

    // A `default(T)` (or bare `default`) for an unconstrained type parameter binds
    // T in its maybe-null state. Query syntax and the equivalent `.Select(...)`
    // method chain run nullable flow analysis differently for that state, so the
    // conversion can surface a warning the query form did not (CS8604/CS8625) and
    // turn a clean build red. Keep such a query in its original syntax.
    private bool CarriesUnconstrainedGenericDefault(
        QueryExpressionSyntax queryExpression)
        => queryExpression
            .DescendantNodes()
            .Any(
                IsUnconstrainedGenericDefault);

    private bool IsUnconstrainedGenericDefault(
        SyntaxNode node)
    {
        if (node is not DefaultExpressionSyntax
            && !node
                .IsKind(
                    SyntaxKind.DefaultLiteralExpression))
        {
            return false;
        }

        return _model
            .GetTypeInfo(
                node)
            .Type is ITypeParameterSymbol
        {
            HasNotNullConstraint: false,
            HasReferenceTypeConstraint: false,
            HasUnmanagedTypeConstraint: false,
            HasValueTypeConstraint: false,
        };
    }

    // A `where` clause binds its operator on the clause itself (GetQueryClauseInfo); an `orderby`
    // does not, the compiler binds OrderBy/ThenBy to each OrderingSyntax, so each ordering is
    // probed with GetSymbolInfo instead.
    private bool BindsToQueryOperators(
        QueryExpressionSyntax queryExpression)
    {
        if (_model
                .GetSymbolInfo(
                    queryExpression
                        .FromClause
                        .Expression)
                .Symbol is null)
        {
            return false;
        }

        return queryExpression
            .Body
            .Clauses
            .All(
                ClauseBindsToOperator);
    }

    private bool ClauseBindsToOperator(
        QueryClauseSyntax clause)
        => clause switch
        {
            OrderByClauseSyntax orderByClause => orderByClause
                .Orderings
                .All(
                    OrderingBindsToOperator),
            _ => _model
                .GetQueryClauseInfo(
                    clause)
                .OperationInfo
                .Symbol is not null,
        };

    private bool OrderingBindsToOperator(
        OrderingSyntax ordering)
        => _model
            .GetSymbolInfo(
                ordering)
            .Symbol is not null;

    private static ExpressionSyntax BuildMethodChain(
        QueryExpressionSyntax queryExpression)
    {
        var syntaxToken
            = queryExpression
                .FromClause
                .Identifier;

        var expressionSyntax
            = Parenthesizable(
                queryExpression
                    .FromClause
                    .Expression);

        foreach (QueryClauseSyntax clause in queryExpression
            .Body
            .Clauses)
        {
            expressionSyntax
                = clause switch
                {
                    WhereClauseSyntax whereClause => AppendWhere(
                        syntaxToken,
                        expressionSyntax,
                        whereClause),
                    OrderByClauseSyntax orderByClause => AppendOrderBy(
                        orderByClause,
                        syntaxToken,
                        expressionSyntax),
                    _ => expressionSyntax,
                };
        }

        var selectClauseSyntax
            = (SelectClauseSyntax)queryExpression
                .Body
                .SelectOrGroup;

        return AppendSelect(
            syntaxToken,
            expressionSyntax,
            selectClauseSyntax);
    }

    // A source looser than member access (a conditional, an assignment) would re-bind under a
    // trailing `.Method(…)`.
    private static ExpressionSyntax Parenthesizable(
        ExpressionSyntax expression)
    {
        var expressionSyntax
            = expression
                .WithoutTrivia();

        return BindsTighterThanMemberAccess(
            expressionSyntax)
            ? expressionSyntax
            : ParenthesizedExpression(
                expressionSyntax);
    }

    private static bool BindsTighterThanMemberAccess(
        ExpressionSyntax expression)
        => expression is IdentifierNameSyntax
            or MemberAccessExpressionSyntax
            or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax
            or ParenthesizedExpressionSyntax
            or ThisExpressionSyntax
            or BaseExpressionSyntax;

    private static InvocationExpressionSyntax AppendWhere(
        SyntaxToken rangeVariable,
        ExpressionSyntax receiver,
        WhereClauseSyntax whereClause)
        => FluentCall(
            Lambda(
                whereClause
                    .Condition,
                rangeVariable),
            "Where",
            receiver);

    private static ExpressionSyntax AppendOrderBy(
        OrderByClauseSyntax orderByClause,
        SyntaxToken rangeVariable,
        ExpressionSyntax receiver)
    {
        var expressionSyntax
            = receiver;

        var isFirstKey
            = true;

        foreach (OrderingSyntax ordering in orderByClause
            .Orderings)
        {
            expressionSyntax
                = FluentCall(
                    Lambda(
                        ordering
                            .Expression,
                        rangeVariable),
                    OrderingMethodName(
                        isFirstKey,
                        ordering),
                    expressionSyntax);

            isFirstKey
                = false;
        }

        return expressionSyntax;
    }

    private static string OrderingMethodName(
        bool isFirstKey,
        OrderingSyntax ordering)
    {
        var isDescending
            = ordering
                .IsKind(
                    SyntaxKind.DescendingOrdering);

        return (
            isFirstKey,
            isDescending) switch
        {
            (true, false) => "OrderBy",
            (true, true) => "OrderByDescending",
            (false, false) => "ThenBy",
            (false, true) => "ThenByDescending",
        };
    }

    // After a `where` or `orderby` an identity `select x` is the no-op the compiler itself
    // elides, so it is dropped here too; the gate keeps a query with no other clause.
    private static ExpressionSyntax AppendSelect(
        SyntaxToken rangeVariable,
        ExpressionSyntax receiver,
        SelectClauseSyntax selectClause)
    {
        if (IsIdentityProjection(
            selectClause
                .Expression,
            rangeVariable))
        {
            return receiver;
        }

        return FluentCall(
            Lambda(
                selectClause
                    .Expression,
                rangeVariable),
            """Select""",
            receiver);
    }

    private static bool IsIdentityProjection(
        ExpressionSyntax projection,
        SyntaxToken rangeVariable)
        => projection is IdentifierNameSyntax identifierName
            && identifierName.Identifier.ValueText == rangeVariable.ValueText;

    private static InvocationExpressionSyntax FluentCall(
        ExpressionSyntax lambda,
        string methodName,
        ExpressionSyntax receiver)
        => InvocationExpression(
            MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                receiver,
                IdentifierName(
                    methodName)),
            ArgumentList(
                SingletonSeparatedList(
                    Argument(
                        lambda))));

    private static SimpleLambdaExpressionSyntax Lambda(
        ExpressionSyntax body,
        SyntaxToken rangeVariable)
        => SimpleLambdaExpression(
            Parameter(
                rangeVariable
                    .WithoutTrivia()),
            body
                .WithoutTrivia());
}
