using System.Collections.Frozen;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds a self-assignment into a compound assignment — <c>x = x OP y</c> → <c>x OP= y</c>
/// — for the arithmetic, bitwise, and shift operators (<c>+ - * / % &amp; | ^ &lt;&lt;
/// &gt;&gt;</c>). The compound form states the intent once and is the idiomatic shape.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: <c>x OP= y</c> evaluates the target <em>once</em>, whereas
/// <c>x = x OP y</c> evaluates it twice — once to read, once to write. For a plain
/// variable or an all-identifier field chain (<c>x</c>, <c>this.x</c>, <c>a.b.c</c>) the
/// two evaluations are identical and the fold is sound; for an indexer (<c>a[i]</c>) or
/// anything containing an invocation the read and the write can observe different state,
/// so those targets are KEPT. The fold therefore fires only when the target is
/// <see cref="IsSideEffectFreeTarget">side-effect-free</see> AND the binary's left
/// operand is the <em>same symbol</em> as the assignment's left (proven via the
/// <see cref="SemanticModel"/>, both symbols non-null). When the binary's left is not the
/// assignment target — <c>x = y + x</c> (left is <c>y</c>) or <c>x = x + y + z</c> (which
/// parses as <c>x = (x + y) + z</c>, left is <c>(x + y)</c>) — the assignment is left
/// unchanged. <c>??</c> and <c>&gt;&gt;&gt;</c> are out of scope: their compound forms
/// need a language-version gate.
/// </para>
/// <para>
/// OPERATOR GUARD: since C# 14 <c>x OP= y</c> first looks for a user-defined compound
/// assignment operator — an instance <c>operator OP=</c> on x's type or a base, on an interface
/// a type parameter is constrained to, or in an extension block — and calls it instead of
/// <c>x = x OP y</c>. Such an operator usually changes x in place where <c>x = x OP y</c> makes
/// a new value, so an alias of x tells them apart (<c>t = t + 5</c> left an alias at 1;
/// <c>t += 5</c> moves it to 6). The fold therefore binds <c>x OP= y</c> speculatively at the
/// assignment and proceeds only when it binds to an operator that is not a user-defined compound
/// one (<c>op_AdditionAssignment</c>, <c>op_CheckedAdditionAssignment</c>, …). The compiler's own
/// overload resolution decides, so a compound operator it would not pick (an extension <c>+=</c>
/// beside the type's own <c>+</c>) does not stop the fold.
/// </para>
/// <para>
/// CONTEXT GUARD: a <see cref="IsInitializerMember">member of an object / collection /
/// <c>with</c> initializer</see> — <c>new T { P = P | x }</c>, <c>obj with { P = P | x }</c>
/// — is syntactically a <see cref="SyntaxKind.SimpleAssignmentExpression"/> too, but a
/// compound assignment is ILLEGAL there (CS0747) and an init-only property cannot be
/// compound-assigned (CS8852), so such an assignment is KEPT.
/// </para>
/// </remarks>
public sealed class CompoundAssignmentRewriter
    : CSharpSyntaxRewriter
{
    // Maps a foldable binary operator kind to its compound-assignment expression kind and
    // the corresponding `OP=` operator-token kind, e.g. AddExpression → (AddAssignment,
    // PlusEqualsToken). The presence of a key is the "is this operator foldable" test.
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

    // The metadata names of the user-defined compound assignment operators (C# 14), checked
    // variants included. An `x OP= y` bound to one of them does not compute `x = x OP y`.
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

        // IsFoldable reads `node` (the ORIGINAL), because the SemanticModel is bound to the
        // pre-pass tree; the rewritten copy is detached. The compound assignment is built
        // from the visited copy so any inner rewrites are preserved.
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

        if (IsInitializerMember(assignment))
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
                binary.Kind()))
        {
            return false;
        }

        if (!IsSideEffectFreeTarget(
            binary.Left))
        {
            return false;
        }

        if (!TargetsSameSymbol(
            assignment.Left,
            binary.Left))
        {
            return false;
        }

        return CompoundFormComputesTheSame(
            assignment,
            binary);
    }

    // An object / collection / `with` initializer member — `new T { Prop = Prop | x }` or
    // `obj with { Prop = Prop | x }`. Syntactically this is a SimpleAssignmentExpression, but
    // a compound assignment (`Prop |= x`) is ILLEGAL as an initializer member declarator
    // (CS0747), and an init-only property cannot be compound-assigned at all (CS8852). The
    // `=` here is an initializer assignment, not a read-modify-write, so it must NOT fold.
    private static bool IsInitializerMember(
        AssignmentExpressionSyntax assignment)
        => assignment.Parent is InitializerExpressionSyntax;

    // A target whose read causes no observable side effect and reads the same store every
    // time: a bare identifier, or a member-access chain of nothing but identifiers rooted at
    // an identifier or `this` (`x`, `this.x`, `a.b.c`). Any invocation, element access, or
    // other expression in the chain is rejected — `x OP= y` reads the target once where
    // `x = x OP y` reads it twice, and only an aliasing-free, side-effect-free target makes
    // those two reads provably equivalent.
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
            memberAccess.Expression);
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

    // Whether `x OP= y`, bound at the assignment, runs `x = x OP y`: it binds, and not to a
    // user-defined compound assignment operator, which would change x in place instead (C# 14).
    // A compound form that does not bind (ambiguous, say) is not proven and is not folded.
    private bool CompoundFormComputesTheSame(
        AssignmentExpressionSyntax assignment,
        BinaryExpressionSyntax binary)
    {
        var compoundAssignment
            = AssignmentExpression(
                CompoundByBinary[binary.Kind()].Expression,
                assignment
                    .Left
                    .WithoutTrivia(),
                binary
                    .Right
                    .WithoutTrivia());

        var iSymbol
            = _model
                .GetSpeculativeSymbolInfo(
                    assignment.SpanStart,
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
                    method.Name);

    private static AssignmentExpressionSyntax BuildCompoundAssignment(
        AssignmentExpressionSyntax assignment,
        BinaryExpressionSyntax binary)
    {
        var (
            expressionKind,
            operatorTokenKind)
            = CompoundByBinary[binary.Kind()];

        // The `OP=` token carries its own single-space padding so the raw output is already
        // well-spaced (`x += 1`); the renderer re-derives spacing either way. The operands
        // are reduced to their bare text and the statement's OUTER trivia — the assignment's
        // leading trivia (on its left operand) and trailing trivia (on the binary's right
        // operand) — is reattached so comments and blank lines around the statement survive.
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
                    assignment.GetLeadingTrivia())
                .WithTrailingTrivia(),
            syntaxToken,
            binary
                .Right
                .WithoutLeadingTrivia()
                .WithTrailingTrivia(
                    assignment.GetTrailingTrivia()));
    }
}
