using System.Text;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Merges a string-concatenation chain, <c>"a" + x + "b"</c>, into one interpolated string,
/// <c>$"a{x}b"</c>, when the merged line fits and every piece formats the same either way
/// (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// <c>+</c> is overloaded (<c>'a' + 'b'</c> is arithmetic, char promoting to int), so the chain
/// must bind to <c>string</c> and every <c>+</c> to the built-in concatenation, not a
/// user-defined operator. A hole calls <c>ISpanFormattable.TryFormat</c> or
/// <c>IFormattable.ToString(null, null)</c> where <c>+</c> calls <c>ToString()</c>, and a type of
/// its own may answer those differently, so every hole's static type must be one that formats
/// the same both ways (<see cref="FormatsTheSameInAHole(ITypeSymbol?)"/>). Only an identifier
/// or member access becomes a hole; a call or indexer keeps the concatenation.
/// </para>
/// <para>
/// A literal's value becomes interpolation text re-escaped for the interpolated-string grammar:
/// braces doubled, <c>"</c>, <c>\</c> and the control characters keeping their escapes.
/// </para>
/// </remarks>
public sealed class ConcatToInterpolationRewriter
    : CSharpSyntaxRewriter
{
    // Null merges every rewritable chain.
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
        if (IsInsideAnotherConcatChain(
            node))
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

        // A merged string must fit on its line (spec § 12); the caller excludes a merge whose
        // line came out past the limit and formats the pass again.
        var merged
            = interpolated
                .WithoutTrivia()
                .ToString();

        if (_ledger is not null)
        {
            if (_ledger
                .IsExcluded(
                    merged))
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

        // A literal brace would have to be doubled (`{{count}}`), which reads worse than the
        // concatenation, a structured-logging template above all.
        if (AnyLiteralHoldsABrace(
            chainRoot))
        {
            return false;
        }

        // A chain of only literals would become a constant interpolated string, a C# 10 feature
        // that fails in a constant context under an older language version (CS8370).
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
            addExpression
                .Left)
            && AllOperatorsAndOperandsAreSafe(
                addExpression
                    .Right);
    }

    // A hole is written on one line, so an operand with a comment or directive between its
    // tokens cannot be one.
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
                memberAccess
                    .Expression),
            ThisExpressionSyntax => true,
            BaseExpressionSyntax => true,
            _ => false,
        };

    // A struct or sealed class implementing neither IFormattable nor ISpanFormattable has its
    // ToString() called in a hole as through `+`; an unsealed class, an interface, object or a
    // type parameter may hold a run-time value that formats otherwise.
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
            } systemType
                when IsInTheSystemNamespace(
                    systemType)
                => true,
            INamedTypeSymbol
            {
                TypeKind: TypeKind.Struct
                    or TypeKind.Class
            } namedType => (namedType
                .IsValueType
                || namedType
                    .IsSealed)
                && !namedType
                    .AllInterfaces
                    .Any(
                        iface => iface is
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

        // A string `+` with a non-string operand resolves to the implicit concatenation, which
        // Roslyn surfaces as no method symbol.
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
                addExpression
                    .Left)
                || AnyLiteralHoldsABrace(
                    addExpression
                        .Right)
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
                addExpression
                    .Left)
                || HasNonLiteralOperand(
                    addExpression
                        .Right);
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
                chainRoot
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                chainRoot
                    .GetTrailingTrivia());
    }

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
                addExpression
                    .Left);

            AppendChain(
                contents,
                addExpression
                    .Right);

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
        if (IsStringLiteral(
            operand))
        {
            AppendText(
                contents,
                (LiteralExpressionSyntax)operand);

            return;
        }

        // The operand is flattened onto one line: an earlier pass may have chopped it (`row`
        // then `.Name`), a hole carrying that break would split the string, and the merged text
        // that names the merge in the ledger would change with the layout, so an excluded merge
        // would be made in the next pass after all.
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

    private static void AppendText(
        List<InterpolatedStringContentSyntax> contents,
        LiteralExpressionSyntax stringLiteral)
    {
        // An emitted empty text token is absent from the output's reparse, and the round-trip
        // check would refuse the file.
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

    private static string EscapeForInterpolatedText(
        string value)
    {
        StringBuilder stringBuilder
            = new(
                value
                    .Length);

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
            _
                when IsUnwritable(
                    character)
                => $"\\u{(int)character:x4}",
            _ => character
                .ToString(),
        };

    // The two Unicode line separators count as new-line characters inside a regular string
    // literal, so they are as unwritable as a control character; `\uXXXX` is the spelling every
    // C# version reads.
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

    // An interpolated string is a primary expression, so parentheses that were load-bearing
    // around the concatenation become noise (IDE0047) once it converts. Only parentheses whose
    // original inner expression was the converted chain are dropped: paren policing is not this
    // rule's business.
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
                        interpolated
                            .GetLeadingTrivia()))
            .WithTrailingTrivia(
                interpolated
                    .GetTrailingTrivia()
                    .AddRange(
                        visited
                            .GetTrailingTrivia()));
    }
}
