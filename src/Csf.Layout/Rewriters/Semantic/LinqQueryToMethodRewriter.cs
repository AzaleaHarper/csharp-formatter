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
/// Two more shapes stay as written because their chain would not compute what the query
/// does. A DEGENERATE query, <c>from x in e select x</c>, is <c>e.Select(x =&gt; x)</c>: a new
/// sequence the compiler does not elide, where dropping the identity select would hand back
/// <c>e</c> itself (<c>query is List&lt;int&gt;</c> turned true). A TYPED range variable,
/// <c>from int x in e</c>, reads <c>e.Cast&lt;int&gt;()</c>, which a chain built from <c>e</c>
/// would lose (no cast, so no <c>InvalidCastException</c>, and <c>object</c> elements that a
/// <c>where x &gt; 1</c> no longer compiles against).
/// </para>
/// <para>
/// The <see cref="SemanticModel"/> confirms each translatable clause binds to a
/// recognised query operator. When binding fails — e.g. the query type does not
/// implement the standard LINQ pattern — the query is left as-is.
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

        // Decide translatability against the ORIGINAL node: its descendants are the
        // ones `_model` was built from, so the semantic probes (operator binding,
        // unconstrained-generic default detection) resolve. The visited copy is used
        // only to BUILD the chain, so any inner rewrites are still carried through.
        if (!IsMechanicallyTranslatable(
            node))
        {
            return queryExpressionSyntax;
        }

        return BuildMethodChain(
            queryExpressionSyntax)
            .WithLeadingTrivia(
                queryExpressionSyntax.GetLeadingTrivia())
            .WithTrailingTrivia(
                queryExpressionSyntax.GetTrailingTrivia());
    }

    // --- translatability gate ---------------------------------------------
    /// <summary>
    /// A query is translatable only when it has a single range variable and every body
    /// clause is a <c>where</c> or <c>orderby</c> ending in a plain <c>select</c> — no
    /// transparent-identifier-introducing clause anywhere.
    /// </summary>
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
                selectClause.Expression,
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

        if (CarriesUnconstrainedGenericDefault(queryExpression))
        {
            return false;
        }

        return BindsToQueryOperators(
            queryExpression);
    }

    private static bool IsTranslatableClause(
        QueryClauseSyntax clause)
        => clause is WhereClauseSyntax or OrderByClauseSyntax;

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
            // The from-clause expression must at least resolve to something.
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
            OrderByClauseSyntax orderByClause =>
                orderByClause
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
        => _model.GetSymbolInfo(ordering).Symbol is not null;

    // --- chain construction -----------------------------------------------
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

    /// <summary>
    /// Parenthesises a <c>from</c>-source expression when it is loose enough that a
    /// trailing <c>.Method(…)</c> would re-bind — a conditional, assignment, etc. A
    /// simple name, member access, or invocation already binds tighter than member
    /// access and is used as-is.
    /// </summary>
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
                whereClause.Condition,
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
                        ordering.Expression,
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

    /// <summary>
    /// The first ordering key is <c>OrderBy</c>/<c>OrderByDescending</c>; subsequent
    /// keys are <c>ThenBy</c>/<c>ThenByDescending</c>. Direction defaults to ascending
    /// when no <c>ascending</c>/<c>descending</c> keyword is present.
    /// </summary>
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

    /// <summary>
    /// Appends a <c>.Select(x =&gt; f)</c> call, unless the projection is the identity
    /// <c>select x</c> — after a <c>where</c> or <c>orderby</c> an identity select is the
    /// no-op the C# compiler itself elides, so it is dropped here too. (A query with no
    /// other clause never gets here: the gate keeps it.)
    /// </summary>
    private static ExpressionSyntax AppendSelect(
        SyntaxToken rangeVariable,
        ExpressionSyntax receiver,
        SelectClauseSyntax selectClause)
    {
        if (IsIdentityProjection(selectClause.Expression, rangeVariable))
        {
            return receiver;
        }

        return FluentCall(
            Lambda(
                selectClause.Expression,
                rangeVariable),
            """Select""",
            receiver);
    }

    private static bool IsIdentityProjection(
        ExpressionSyntax projection,
        SyntaxToken rangeVariable)
        => projection is IdentifierNameSyntax identifierName
            && identifierName.Identifier.ValueText == rangeVariable.ValueText;

    // --- syntax helpers ----------------------------------------------------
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
                Identifier(
                    rangeVariable.ValueText)),
            body.WithoutTrivia());
}
