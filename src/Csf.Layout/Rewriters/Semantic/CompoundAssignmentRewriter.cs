using System.Collections.Frozen;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds <c>x = x OP y</c> into <c>x OP= y</c> for the arithmetic, bitwise and shift
/// operators (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// <c>x OP= y</c> evaluates the target once where <c>x = x OP y</c> evaluates it twice, so the
/// fold is sound only for a target whose two reads are provably the same store (an identifier
/// or an all-identifier chain) that binds to the same symbol on both sides. <c>x = y + x</c> and
/// <c>x = x + y + z</c> (which parses as <c>(x + y) + z</c>) are left alone. <c>??</c> and
/// <c>&gt;&gt;&gt;</c> are out of scope: their compound forms need a language-version gate.
/// </para>
/// <para>
/// Since C# 14 <c>x OP= y</c> first looks for a user-defined compound assignment operator and
/// calls it instead of <c>x = x OP y</c>; such an operator usually changes <c>x</c> in place
/// where the binary form makes a new value, so an alias of <c>x</c> would tell them apart. The
/// compound form is therefore bound speculatively and the fold proceeds only when the compiler's
/// own overload resolution picks no such operator.
/// </para>
/// </remarks>
public sealed class CompoundAssignmentRewriter
    : CSharpSyntaxRewriter
{
    private static readonly Dictionary<
        SyntaxKind,
        (SyntaxKind Expression, SyntaxKind OperatorToken)>
            CompoundByBinary
                = new()
                {
                    [SyntaxKind.AddExpression]
                        = (
                            SyntaxKind.AddAssignmentExpression,
                            SyntaxKind.PlusEqualsToken),
                    [SyntaxKind.BitwiseAndExpression]
                        = (
                            SyntaxKind.AndAssignmentExpression,
                            SyntaxKind.AmpersandEqualsToken),
                    [SyntaxKind.BitwiseOrExpression]
                        = (
                            SyntaxKind.OrAssignmentExpression,
                            SyntaxKind.BarEqualsToken),
                    [SyntaxKind.DivideExpression]
                        = (
                            SyntaxKind.DivideAssignmentExpression,
                            SyntaxKind.SlashEqualsToken),
                    [SyntaxKind.ExclusiveOrExpression]
                        = (
                            SyntaxKind.ExclusiveOrAssignmentExpression,
                            SyntaxKind.CaretEqualsToken),
                    [SyntaxKind.LeftShiftExpression]
                        = (
                            SyntaxKind.LeftShiftAssignmentExpression,
                            SyntaxKind.LessThanLessThanEqualsToken),
                    [SyntaxKind.ModuloExpression]
                        = (
                            SyntaxKind.ModuloAssignmentExpression,
                            SyntaxKind.PercentEqualsToken),
                    [SyntaxKind.MultiplyExpression]
                        = (
                            SyntaxKind.MultiplyAssignmentExpression,
                            SyntaxKind.AsteriskEqualsToken),
                    [SyntaxKind.RightShiftExpression]
                        = (
                            SyntaxKind.RightShiftAssignmentExpression,
                            SyntaxKind.GreaterThanGreaterThanEqualsToken),
                    [SyntaxKind.SubtractExpression]
                        = (
                            SyntaxKind.SubtractAssignmentExpression,
                            SyntaxKind.MinusEqualsToken),
                };

    private static readonly FrozenSet<string> UserDefinedCompoundOperatorNames
        = new[]
        {
            "op_AdditionAssignment",
            "op_BitwiseAndAssignment",
            "op_BitwiseOrAssignment",
            "op_CheckedAdditionAssignment",
            "op_CheckedDivisionAssignment",
            "op_CheckedMultiplicationAssignment",
            "op_CheckedSubtractionAssignment",
            "op_DivisionAssignment",
            "op_ExclusiveOrAssignment",
            "op_LeftShiftAssignment",
            "op_ModulusAssignment",
            "op_MultiplicationAssignment",
            "op_RightShiftAssignment",
            "op_SubtractionAssignment",
            "op_UnsignedRightShiftAssignment",
        }
            .ToFrozenSet(
                StringComparer.Ordinal);

    private readonly SemanticModel _model;

    public CompoundAssignmentRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitAssignmentExpression(
        AssignmentExpressionSyntax node)
    {
        var assignmentExpressionSyntax
            = (AssignmentExpressionSyntax)base
                .VisitAssignmentExpression(
                    node)!;

        // Binding reads the original node: the model is bound to the pre-pass tree.
        if (!IsFoldable(
            node))
        {
            return assignmentExpressionSyntax;
        }

        return BuildCompoundAssignment(
            assignmentExpressionSyntax,
            (BinaryExpressionSyntax)assignmentExpressionSyntax
                .Right);
    }

    private bool IsFoldable(
        AssignmentExpressionSyntax assignment)
    {
        if (!assignment
            .IsKind(
                SyntaxKind.SimpleAssignmentExpression))
        {
            return false;
        }

        if (IsInitializerMember(
            assignment))
        {
            return false;
        }

        if (assignment
                .Right is not BinaryExpressionSyntax binary)
        {
            return false;
        }

        if (!CompoundByBinary
            .ContainsKey(
                binary
                    .Kind()))
        {
            return false;
        }

        if (!IsSideEffectFreeTarget(
            binary
                .Left))
        {
            return false;
        }

        if (!TargetsSameSymbol(
            assignment
                .Left,
            binary
                .Left))
        {
            return false;
        }

        return CompoundFormComputesTheSame(
            assignment,
            binary);
    }

    // `new T { P = P | x }` is a SimpleAssignmentExpression too, but a compound assignment is
    // illegal as an initializer member (CS0747) and on an init-only property (CS8852).
    private static bool IsInitializerMember(
        AssignmentExpressionSyntax assignment)
        => assignment.Parent is InitializerExpressionSyntax;

    // An indexer or an invocation in the chain can read different state on the two evaluations
    // of `x = x OP y`, so only an identifier chain rooted at an identifier or `this` qualifies.
    private static bool IsSideEffectFreeTarget(
        ExpressionSyntax expression)
    {
        if (expression is IdentifierNameSyntax)
        {
            return true;
        }

        if (expression is ThisExpressionSyntax)
        {
            return true;
        }

        if (expression is not MemberAccessExpressionSyntax memberAccess)
        {
            return false;
        }

        if (memberAccess
                .Name is not IdentifierNameSyntax)
        {
            return false;
        }

        return IsSideEffectFreeTarget(
            memberAccess
                .Expression);
    }

    private bool TargetsSameSymbol(
        ExpressionSyntax assignmentLeft,
        ExpressionSyntax binaryLeft)
    {
        var assignmentSymbol
            = _model
                .GetSymbolInfo(
                    assignmentLeft)
                .Symbol;

        var binarySymbol
            = _model
                .GetSymbolInfo(
                    binaryLeft)
                .Symbol;

        if (assignmentSymbol is null
            || binarySymbol is null)
        {
            return false;
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                assignmentSymbol,
                binarySymbol);
    }

    // A compound form that does not bind (ambiguous, say) proves nothing and is not folded.
    private bool CompoundFormComputesTheSame(
        AssignmentExpressionSyntax assignment,
        BinaryExpressionSyntax binary)
    {
        var compoundAssignment
            = AssignmentExpression(
                CompoundByBinary[binary.Kind()]
                    .Expression,
                assignment
                    .Left
                    .WithoutTrivia(),
                binary
                    .Right
                    .WithoutTrivia());

        var iSymbol
            = _model
                .GetSpeculativeSymbolInfo(
                    assignment
                        .SpanStart,
                    compoundAssignment,
                    SpeculativeBindingOption.BindAsExpression)
                .Symbol;

        return iSymbol is not null
            && !IsUserDefinedCompoundOperator(
                iSymbol);
    }

    private static bool IsUserDefinedCompoundOperator(
        ISymbol symbol)
        => symbol is IMethodSymbol
        {
            MethodKind: MethodKind.UserDefinedOperator
        } method
            && UserDefinedCompoundOperatorNames
                .Contains(
                    method
                        .Name);

    private static AssignmentExpressionSyntax BuildCompoundAssignment(
        AssignmentExpressionSyntax assignment,
        BinaryExpressionSyntax binary)
    {
        var (
            expressionKind,
            operatorTokenKind)
            = CompoundByBinary[binary.Kind()];

        // The assignment's outer trivia is reattached so comments and blank lines around the
        // statement survive.
        var syntaxToken
            = Token(
                operatorTokenKind)
                .WithLeadingTrivia(
                    Space)
                .WithTrailingTrivia(
                    Space);

        return AssignmentExpression(
            expressionKind,
            assignment
                .Left
                .WithLeadingTrivia(
                    assignment
                        .GetLeadingTrivia())
                .WithTrailingTrivia(),
            syntaxToken,
            binary
                .Right
                .WithoutLeadingTrivia()
                .WithTrailingTrivia(
                    assignment
                        .GetTrailingTrivia()));
    }
}
