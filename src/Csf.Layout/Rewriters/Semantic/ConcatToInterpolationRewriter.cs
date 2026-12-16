using System.Text;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a string-concatenation chain — <c>"a" + x + "b"</c> — into the
/// equivalent interpolated string — <c>$"a{x}b"</c> (spec § 4.12). Interpolation
/// reads better than a run of <c>+</c> operators and is the canonical modern form.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: <c>+</c> is overloaded. <c>1 + 2</c> is integer addition;
/// <c>'a' + 'b'</c> is <em>also</em> arithmetic (char promotes to int). Only a
/// <c>+</c> whose operands make the chain <em>string</em>-typed is concatenation.
/// This rewriter consults the <see cref="SemanticModel"/> and proceeds only when:
/// </para>
/// <list type="number">
///   <item>
///     The whole <c>+</c> chain resolves to a <see cref="ITypeSymbol"/> of
///     <c>System.String</c> — so the result is a string, not a number.
///   </item>
///   <item>
///     <em>Every</em> <c>+</c> in the chain resolves to a built-in string-concat
///     operator. A user-defined <c>operator +</c> would not be plain concatenation.
///   </item>
///   <item>
///     No operand is itself an interpolated string — interpolating an interpolated
///     string is pointless churn, so such a chain is left alone (idempotence).
///   </item>
///   <item>
///     Every non-literal operand is a <em>simple</em> expression — an identifier or
///     a member access. A method call or indexer could carry a side effect; folding
///     it into an interpolation hole is still order-preserving here, but keeping the
///     conservative bar matches the plan and avoids surprising rewrites.
///   </item>
///   <item>
///     No such operand holds a comment or directive between its tokens: its hole is
///     written on one line, whatever line breaks the operand held.
///   </item>
///   <item>
///     Every such operand's static type formats the same in a hole as through <c>+</c>
///     (<see cref="FormatsTheSameInAHole(ITypeSymbol?)"/>). <c>+</c> calls the value's
///     <c>ToString()</c>; a hole calls <c>ISpanFormattable.TryFormat</c> or
///     <c>IFormattable.ToString(null, null)</c> when the value at run time has them, and a
///     type of its own may answer those differently (a sealed <c>Money</c> whose
///     <c>ToString()</c> said "plain" printed "formatted" once folded).
///   </item>
/// </list>
/// <para>
/// A string literal operand contributes its <em>value</em> as interpolation text,
/// re-escaped for the interpolated-string grammar: <c>{</c> and <c>}</c> are doubled
/// and <c>"</c>, <c>\</c> and the control characters keep their escapes. Every other
/// operand becomes an <see cref="InterpolationSyntax"/> hole. When any guard fails,
/// the concatenation is KEPT verbatim.
/// </para>
/// </remarks>
public sealed class ConcatToInterpolationRewriter
    : CSharpSyntaxRewriter
{
    // The merges of this file made so far and those that must not be made (a merge whose
    // line came out past the limit); null merges every rewritable chain.
    private readonly ConcatMergeLedger? _ledger;

    private readonly SemanticModel _model;

    public ConcatToInterpolationRewriter(
        SemanticModel model,
        ConcatMergeLedger? ledger = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;

        _ledger
            = ledger;
    }

    public override SyntaxNode? VisitBinaryExpression(
        BinaryExpressionSyntax node)
    {
        // A nested `+` is handled as part of its outermost chain, not on its own.
        if (IsInsideAnotherConcatChain(node))
        {
            return base
                .VisitBinaryExpression(
                    node);
        }

        if (!IsRewritableConcatChain(
            node))
        {
            return base
                .VisitBinaryExpression(
                    node);
        }

        var interpolated
            = BuildInterpolatedString(
                node);

        // A merged string must fit on its line (spec § 4.12). FormatRunner excludes a merge
        // whose line came out past the limit and formats the pass again, and the
        // concatenation then stays as written.
        var merged
            = interpolated
                .WithoutTrivia()
                .ToString();

        if (_ledger is not null)
        {
            if (_ledger.IsExcluded(merged))
            {
                return base
                    .VisitBinaryExpression(
                        node);
            }

            _ledger
                .Record(
                    merged);
        }

        return interpolated;
    }

    private static bool IsInsideAnotherConcatChain(
        BinaryExpressionSyntax binaryExpression)
        => binaryExpression
            .IsKind(
                SyntaxKind.AddExpression)
            && binaryExpression
                .Parent is BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression
            };

    private bool IsRewritableConcatChain(
        BinaryExpressionSyntax chainRoot)
    {
        if (!chainRoot
            .IsKind(
                SyntaxKind.AddExpression))
        {
            return false;
        }

        if (!ChainIsStringTyped(
            chainRoot))
        {
            return false;
        }

        if (!AllOperatorsAndOperandsAreSafe(
            chainRoot))
        {
            return false;
        }

        // A literal holding `{` or `}` would have to double it in the interpolated string
        // (`Count:{count}` becomes `{{count}}`), which reads worse than the concatenation,
        // a structured-logging template above all: such a chain stays as written.
        if (AnyLiteralHoldsABrace(chainRoot))
        {
            return false;
        }

        // A chain of only string literals has no interpolation holes: converting it
        // to $"..." gains nothing and produces a CONSTANT interpolated string (a C# 10
        // feature) that fails in a constant context — attribute argument / const
        // initializer — under an older language version (CS8370, Stateless's
        // InternalsVisibleTo). Convert only a chain with a real hole.
        return HasNonLiteralOperand(
            chainRoot);
    }

    private bool ChainIsStringTyped(
        BinaryExpressionSyntax chainRoot)
        => _model
            .GetTypeInfo(
                chainRoot)
            .Type is
        {
            SpecialType: SpecialType.System_String
        };

    private bool AllOperatorsAndOperandsAreSafe(
        ExpressionSyntax expression)
    {
        if (expression is not BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression
            } addExpression)
        {
            return OperandIsSafe(
                expression)
                && (IsStringLiteral(
                    expression)
                    || FormatsTheSameInAHole(
                        _model
                            .GetTypeInfo(
                                expression)
                            .Type));
        }

        if (!ResolvesToBuiltinStringConcat(
            addExpression))
        {
            return false;
        }

        return AllOperatorsAndOperandsAreSafe(
            addExpression.Left)
            && AllOperatorsAndOperandsAreSafe(
                addExpression.Right);
    }

    /// <summary>
    /// An operand is safe to fold into an interpolation when it is a string literal
    /// (becomes text) or a simple, side-effect-free reference (becomes a hole) with no
    /// comment or directive between its tokens: a hole is written on one line (see
    /// <see cref="AppendOperand"/>). An already-interpolated string, a method call, or
    /// anything more complex KEEPS the concatenation.
    /// </summary>
    private static bool OperandIsSafe(
        ExpressionSyntax operand)
        => IsStringLiteral(
            operand)
            || IsSimpleReference(
                operand)
                && CommentVisitor
                    .HasNothingButWhitespaceInside(
                        operand);

    private static bool IsSimpleReference(
        ExpressionSyntax operand)
        => operand switch
        {
            IdentifierNameSyntax => true,
            LiteralExpressionSyntax => true,
            MemberAccessExpressionSyntax memberAccess => IsSimpleReference(
                memberAccess.Expression),
            ThisExpressionSyntax => true,
            BaseExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// Whether a value of static type <paramref name="type"/> comes out the same in a hole as
    /// through <c>+</c>: a string, char, bool, built-in number, decimal, enum, <c>DateTime</c>,
    /// <c>DateTimeOffset</c>, <c>TimeSpan</c>, <c>Guid</c>, <c>DateOnly</c> or
    /// <c>TimeOnly</c>, a nullable one of those, or a struct or sealed class that implements
    /// neither <c>IFormattable</c> nor <c>ISpanFormattable</c>, whose hole calls
    /// <c>ToString()</c> as <c>+</c> does. Any other type (a class not sealed, an interface,
    /// <c>object</c>, a type parameter) may hold a value at run time that formats otherwise.
    /// </summary>
    private static bool FormatsTheSameInAHole(
        ITypeSymbol? type)
        => type switch
        {
            INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable => FormatsTheSameInAHole(
                nullable
                    .TypeArguments[0]),

            {
                TypeKind: TypeKind.Enum
            } => true,

            {
                SpecialType: SpecialType.System_String
                    or SpecialType.System_Char
                    or SpecialType.System_Boolean
                    or SpecialType.System_SByte
                    or SpecialType.System_Byte
                    or SpecialType.System_Int16
                    or SpecialType.System_UInt16
                    or SpecialType.System_Int32
                    or SpecialType.System_UInt32
                    or SpecialType.System_Int64
                    or SpecialType.System_UInt64
                    or SpecialType.System_IntPtr
                    or SpecialType.System_UIntPtr
                    or SpecialType.System_Single
                    or SpecialType.System_Double
                    or SpecialType.System_Decimal
                    or SpecialType.System_DateTime
            } => true,
            INamedTypeSymbol
            {
                Name: "DateTimeOffset"
                    or "TimeSpan"
                    or "Guid"
                    or "DateOnly"
                    or "TimeOnly",
                Arity: 0
            } systemType when IsInTheSystemNamespace(systemType) => true,
            INamedTypeSymbol
            {
                TypeKind: TypeKind.Struct
                    or TypeKind.Class
            } namedType =>
                (namedType.IsValueType || namedType.IsSealed)
                && !namedType
                    .AllInterfaces
                    .Any(
                        iface =>
                            iface is
                            {
                                Name: "IFormattable"
                                    or "ISpanFormattable",
                                Arity: 0
                            }
                            && IsInTheSystemNamespace(
                                iface)),
            _ => false,
        };

    private static bool IsInTheSystemNamespace(
        INamedTypeSymbol type)
        => type
            .ContainingNamespace is
        {
            Name: "System",
            ContainingNamespace.IsGlobalNamespace: true
        };

    private bool ResolvesToBuiltinStringConcat(
        BinaryExpressionSyntax addExpression)
    {
        var iSymbol
            = _model
                .GetSymbolInfo(
                    addExpression)
                .Symbol;

        // No symbol: a string `+` with a non-string operand resolves to the implicit
        // string-concat overload, which Roslyn does not surface as a method symbol.
        if (iSymbol is null)
        {
            return true;
        }

        return iSymbol is IMethodSymbol
        {
            MethodKind: MethodKind.BuiltinOperator
        }
            && _model
                .GetTypeInfo(
                    addExpression)
                .Type is
            {
                SpecialType: SpecialType.System_String
            };
    }

    private static bool AnyLiteralHoldsABrace(
        ExpressionSyntax expression)
        => expression is BinaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.AddExpression
        } addExpression
            ? AnyLiteralHoldsABrace(
                addExpression.Left)
                || AnyLiteralHoldsABrace(
                    addExpression.Right)
            : expression is LiteralExpressionSyntax
            {
                RawKind: (int)SyntaxKind.StringLiteralExpression
            } literal
                && literal.Token.ValueText.AsSpan().IndexOfAny('{', '}') >= 0;

    private static bool HasNonLiteralOperand(
        ExpressionSyntax expression)
    {
        if (expression is BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression
            } addExpression)
        {
            return HasNonLiteralOperand(
                addExpression.Left)
                || HasNonLiteralOperand(
                    addExpression.Right);
        }

        return !IsStringLiteral(
            expression);
    }

    private static InterpolatedStringExpressionSyntax BuildInterpolatedString(
        BinaryExpressionSyntax chainRoot)
    {
        List<InterpolatedStringContentSyntax> contents
            = [];

        AppendChain(
            contents,
            chainRoot);

        return InterpolatedStringExpression(
            Token(
                SyntaxKind.InterpolatedStringStartToken),
            List(
                contents),
            Token(
                SyntaxKind.InterpolatedStringEndToken))
            .WithLeadingTrivia(
                chainRoot.GetLeadingTrivia())
            .WithTrailingTrivia(
                chainRoot.GetTrailingTrivia());
    }

    /// <summary>
    /// Flattens the left-associative <c>+</c> chain in source order, appending each
    /// operand as interpolation text (string literals) or a hole (everything else).
    /// </summary>
    private static void AppendChain(
        List<InterpolatedStringContentSyntax> contents,
        ExpressionSyntax expression)
    {
        if (expression is BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddExpression
            } addExpression)
        {
            AppendChain(
                contents,
                addExpression.Left);

            AppendChain(
                contents,
                addExpression.Right);

            return;
        }

        AppendOperand(
            contents,
            expression);
    }

    private static void AppendOperand(
        List<InterpolatedStringContentSyntax> contents,
        ExpressionSyntax operand)
    {
        if (IsStringLiteral(operand))
        {
            AppendText(
                contents,
                (LiteralExpressionSyntax)operand);

            return;
        }

        // The hole holds the operand on one line. csf's own layout of the concatenation may
        // have broken it in an earlier pass (a value's member chops below it: `row` then
        // `.Name`), and a hole carrying that break would be laid out across lines, splitting
        // the string; the merged text, which names the merge in the ledger, would then
        // change with the layout, so a merge excluded for running past the line would be
        // made in the next pass after all.
        contents
            .Add(
                Interpolation(
                    operand
                        .WithoutTrivia()
                        .NormalizeSpacing()));
    }

    private static bool IsStringLiteral(
        ExpressionSyntax operand)
        => operand is LiteralExpressionSyntax
        {
            RawKind: (int)SyntaxKind.StringLiteralExpression
        };

    /// <summary>
    /// Appends a string literal's value as interpolation text. Consecutive literals
    /// merge into one text token so <c>"a" + "b"</c> yields <c>$"ab"</c>.
    /// </summary>
    private static void AppendText(
        List<InterpolatedStringContentSyntax> contents,
        LiteralExpressionSyntax stringLiteral)
    {
        // An empty literal adds no text (`prefix + ""` is `$"{prefix}"`). Emitted, its empty
        // text token was not in the output's reparse, so the round-trip check refused the
        // file (2026-12-12).
        if (stringLiteral.Token.ValueText.Length == 0)
        {
            return;
        }

        var text
            = EscapeForInterpolatedText(
                stringLiteral
                    .Token
                    .ValueText);

        if (contents is [
                ..,
                InterpolatedStringTextSyntax previousText
            ])
        {
            var mergedText
                = $"{previousText
                    .TextToken
                    .Text}{text}";

            var mergedValue
                = $"{previousText
                    .TextToken
                    .ValueText}{stringLiteral
                    .Token
                    .ValueText}";

            contents[^1]
                = InterpolatedStringText(
                    InterpolatedTextToken(
                        mergedText,
                        mergedValue));

            return;
        }

        contents
            .Add(
                InterpolatedStringText(
                    InterpolatedTextToken(
                        text,
                        stringLiteral
                            .Token
                            .ValueText)));
    }

    /// <summary>
    /// Re-escapes a raw string value for the interpolated-string text grammar:
    /// <c>{</c>/<c>}</c> are doubled, <c>"</c> and <c>\</c> keep their backslash
    /// escapes, the common control characters keep their escape sequences, and every other
    /// control character or line separator is written as <c>\uXXXX</c> (it used to be
    /// written raw, which put a U+001B byte in the source for <c>"\e[0m" + x</c>).
    /// </summary>
    private static string EscapeForInterpolatedText(
        string value)
    {
        StringBuilder stringBuilder
            = new(
                value.Length);

        foreach (char character in value)
        {
            stringBuilder
                .Append(
                    EscapeCharacter(
                        character));
        }

        return stringBuilder
            .ToString();
    }

    private static string EscapeCharacter(
        char character)
        => character switch
        {
            '"' => "\\\"",
            '\0' => "\\0",
            '\\' => "\\\\",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            '{' => "{{",
            '}' => "}}",
            _ when IsUnwritable(character) => $"\\u{(int)character:x4}",
            _ =>
                character
                    .ToString(),
        };

    // A character the string grammar cannot hold as itself: every control character
    // (U+0000-U+001F, U+007F-U+009F; `\e`, `\u001b`, `\x1b` all decode to one of these)
    // and the two Unicode line separators, which C# counts as new-line characters inside
    // a regular string literal. Written back as `\uXXXX`, the spelling every C# version
    // reads. The shorthands above cover the common ones first.
    private static bool IsUnwritable(
        char character)
        => char
            .IsControl(
                character)
            || character is '\u2028'
                or '\u2029';

    private static SyntaxToken InterpolatedTextToken(
        string text,
        string value)
        => Token(
            default,
            SyntaxKind.InterpolatedStringTextToken,
            text,
            value,
            default);

    // Drops parens made redundant BY the conversion (#284): `("a" + b)`
    // becomes `($"a{b}")`, but an interpolated string is a primary
    // expression, so the wrapper that was load-bearing for the concat is
    // pure noise (IDE0047) in every context. Scoped to the conversion —
    // the ORIGINAL inner expression must be the concat chain — so a
    // `($"...")` already in the source is left alone (paren policing is
    // not this rule's business, and idempotency needs no second-pass
    // rewrite).
    public override SyntaxNode? VisitParenthesizedExpression(
        ParenthesizedExpressionSyntax node)
    {
        var visited
            = (ParenthesizedExpressionSyntax)base
                .VisitParenthesizedExpression(
                    node)!;

        if (!node
                .Expression
                .IsKind(
                    SyntaxKind.AddExpression)
            || visited
                .Expression is not InterpolatedStringExpressionSyntax interpolated)
        {
            return visited;
        }

        return interpolated
            .WithLeadingTrivia(
                visited
                    .GetLeadingTrivia()
                    .AddRange(
                        interpolated.GetLeadingTrivia()))
            .WithTrailingTrivia(
                interpolated
                    .GetTrailingTrivia()
                    .AddRange(
                        visited.GetTrailingTrivia()));
    }
}
