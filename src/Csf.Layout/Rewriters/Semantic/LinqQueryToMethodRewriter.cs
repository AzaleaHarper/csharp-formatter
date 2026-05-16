using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites LINQ <em>query</em> syntax into <em>method</em> syntax (spec § 4.12) —
/// <c>from x in xs where p select f</c> becomes <c>xs.Where(x =&gt; p).Select(x =&gt; f)</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only the mechanically-translatable single-range-variable shape is converted: a query
/// whose body is a flat <c>from</c> / <c>where</c> / <c>orderby</c> / <c>select</c>
/// chain with no transparent identifier. The C# compiler synthesises a transparent
/// identifier (a tuple-like anonymous type) for a <c>let</c> clause, a second
/// <c>from</c> (<c>SelectMany</c>), a <c>join</c>, a <c>group … by</c>, or an
/// <c>into</c> continuation; the resulting method-syntax lambdas reference fields of
/// that synthetic type, which cannot be reproduced from the source range variable. Per
/// the spec's "fall back to query syntax for transparent-identifier patterns that
/// can't be mechanically rewritten" clause, any query containing one of those clauses
/// is returned unchanged.
/// </para>
/// <para>
/// The <see cref="SemanticModel"/> confirms each translatable clause binds to a
/// recognised query operator. When binding fails — e.g. the query type does not
/// implement the standard LINQ pattern — the query is left as-is.
/// </para>
/// </remarks>
public sealed class LinqQueryToMethodRewriter : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public LinqQueryToMethodRewriter(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
    }

    public override SyntaxNode? VisitQueryExpression(QueryExpressionSyntax node)
    {
        QueryExpressionSyntax queryExpression = (QueryExpressionSyntax)base.VisitQueryExpression(node)!;

        if (!IsMechanicallyTranslatable(queryExpression))
        {
            return queryExpression;
        }

        return BuildMethodChain(queryExpression)
            .WithLeadingTrivia(queryExpression.GetLeadingTrivia())
            .WithTrailingTrivia(queryExpression.GetTrailingTrivia());
    }

    // --- translatability gate ---------------------------------------------

    /// <summary>
    /// A query is translatable only when it has a single range variable and every body
    /// clause is a <c>where</c> or <c>orderby</c> ending in a plain <c>select</c> — no
    /// transparent-identifier-introducing clause anywhere.
    /// </summary>
    private bool IsMechanicallyTranslatable(QueryExpressionSyntax queryExpression)
    {
        QueryBodySyntax queryBody = queryExpression.Body;

        if (queryBody.Continuation is not null)
        {
            return false;
        }

        if (queryBody.SelectOrGroup is not SelectClauseSyntax)
        {
            return false;
        }

        if (!queryBody.Clauses.All(IsTranslatableClause))
        {
            return false;
        }

        return BindsToQueryOperators(queryExpression);
    }

    private static bool IsTranslatableClause(QueryClauseSyntax clause) =>
        clause is WhereClauseSyntax or OrderByClauseSyntax;

    /// <summary>
    /// Confirms the <c>from</c> source and every body clause bind to a query operator
    /// method. An unbound clause means the receiver does not implement the standard
    /// LINQ pattern, so the rewrite would not compile.
    /// </summary>
    /// <remarks>
    /// A <c>where</c> clause binds its operator on the <see cref="QueryClauseSyntax"/>
    /// itself, reachable via <c>GetQueryClauseInfo</c>. An <c>orderby</c> clause does
    /// not — the compiler binds <c>OrderBy</c>/<c>ThenBy</c> to each
    /// <see cref="OrderingSyntax"/>, so each ordering is probed with
    /// <c>GetSymbolInfo</c> instead.
    /// </remarks>
    private bool BindsToQueryOperators(QueryExpressionSyntax queryExpression)
    {
        if (_model.GetSymbolInfo(queryExpression.FromClause.Expression).Symbol is null)
        {
            // The from-clause expression must at least resolve to something.
            return false;
        }

        return queryExpression.Body.Clauses.All(ClauseBindsToOperator);
    }

    private bool ClauseBindsToOperator(QueryClauseSyntax clause) => clause switch
    {
        OrderByClauseSyntax orderByClause => orderByClause.Orderings.All(OrderingBindsToOperator),
        _ => _model.GetQueryClauseInfo(clause).OperationInfo.Symbol is not null,
    };

    private bool OrderingBindsToOperator(OrderingSyntax ordering) =>
        _model.GetSymbolInfo(ordering).Symbol is not null;

    // --- chain construction -----------------------------------------------

    private static ExpressionSyntax BuildMethodChain(QueryExpressionSyntax queryExpression)
    {
        SyntaxToken rangeVariable = queryExpression.FromClause.Identifier;
        ExpressionSyntax receiver = Parenthesizable(queryExpression.FromClause.Expression);

        foreach (QueryClauseSyntax clause in queryExpression.Body.Clauses)
        {
            receiver = clause switch
            {
                WhereClauseSyntax whereClause => AppendWhere(receiver, rangeVariable, whereClause),
                OrderByClauseSyntax orderByClause => AppendOrderBy(receiver, rangeVariable, orderByClause),
                _ => receiver,
            };
        }

        SelectClauseSyntax selectClause = (SelectClauseSyntax)queryExpression.Body.SelectOrGroup;
        return AppendSelect(receiver, rangeVariable, selectClause);
    }

    private static InvocationExpressionSyntax AppendWhere(
        ExpressionSyntax receiver,
        SyntaxToken rangeVariable,
        WhereClauseSyntax whereClause) =>
        FluentCall(receiver, "Where", Lambda(rangeVariable, whereClause.Condition));

    private static ExpressionSyntax AppendOrderBy(
        ExpressionSyntax receiver,
        SyntaxToken rangeVariable,
        OrderByClauseSyntax orderByClause)
    {
        ExpressionSyntax current = receiver;
        bool isFirstKey = true;

        foreach (OrderingSyntax ordering in orderByClause.Orderings)
        {
            current = FluentCall(
                current,
                OrderingMethodName(ordering, isFirstKey),
                Lambda(rangeVariable, ordering.Expression));
            isFirstKey = false;
        }

        return current;
    }

    /// <summary>
    /// The first ordering key is <c>OrderBy</c>/<c>OrderByDescending</c>; subsequent
    /// keys are <c>ThenBy</c>/<c>ThenByDescending</c>. Direction defaults to ascending
    /// when no <c>ascending</c>/<c>descending</c> keyword is present.
    /// </summary>
    private static string OrderingMethodName(OrderingSyntax ordering, bool isFirstKey)
    {
        bool isDescending = ordering.IsKind(SyntaxKind.DescendingOrdering);
        return (isFirstKey, isDescending) switch
        {
            (true, false) => "OrderBy",
            (true, true) => "OrderByDescending",
            (false, false) => "ThenBy",
            (false, true) => "ThenByDescending",
        };
    }

    /// <summary>
    /// Appends a <c>.Select(x =&gt; f)</c> call, unless the projection is the identity
    /// <c>select x</c> — an identity select is the no-op the C# compiler itself elides,
    /// so it is dropped here too.
    /// </summary>
    private static ExpressionSyntax AppendSelect(
        ExpressionSyntax receiver,
        SyntaxToken rangeVariable,
        SelectClauseSyntax selectClause)
    {
        if (IsIdentityProjection(selectClause.Expression, rangeVariable))
        {
            return receiver;
        }

        return FluentCall(receiver, "Select", Lambda(rangeVariable, selectClause.Expression));
    }

    private static bool IsIdentityProjection(ExpressionSyntax projection, SyntaxToken rangeVariable) =>
        projection is IdentifierNameSyntax identifierName
        && identifierName.Identifier.ValueText == rangeVariable.ValueText;

    // --- syntax helpers ----------------------------------------------------

    private static InvocationExpressionSyntax FluentCall(
        ExpressionSyntax receiver,
        string methodName,
        ExpressionSyntax lambda) =>
        InvocationExpression(
            MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                receiver,
                IdentifierName(methodName)),
            ArgumentList(SingletonSeparatedList(Argument(lambda))));

    private static SimpleLambdaExpressionSyntax Lambda(SyntaxToken rangeVariable, ExpressionSyntax body) =>
        SimpleLambdaExpression(
            Parameter(Identifier(rangeVariable.ValueText)),
            body.WithoutTrivia());

    /// <summary>
    /// Parenthesises a <c>from</c>-source expression when it is loose enough that a
    /// trailing <c>.Method(…)</c> would re-bind — a conditional, assignment, etc. A
    /// simple name, member access, or invocation already binds tighter than member
    /// access and is used as-is.
    /// </summary>
    private static ExpressionSyntax Parenthesizable(ExpressionSyntax expression)
    {
        ExpressionSyntax bare = expression.WithoutTrivia();
        return BindsTighterThanMemberAccess(bare) ? bare : ParenthesizedExpression(bare);
    }

    private static bool BindsTighterThanMemberAccess(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax
            or MemberAccessExpressionSyntax
            or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax
            or ParenthesizedExpressionSyntax
            or ThisExpressionSyntax
            or BaseExpressionSyntax;
}
