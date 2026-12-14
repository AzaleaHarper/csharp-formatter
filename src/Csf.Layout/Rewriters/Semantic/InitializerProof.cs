using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Decides from the compiled code whether the initializers of a field, a property or an
/// event field run no code (spec § 4.7, initialization order), for
/// <see cref="MemberReorderRewriter"/>, which sees only syntax. An initializer's operation
/// tree holds the conversion of its value to the member's type, so a value that runs
/// nothing itself is proven only when that conversion is the language's own.
/// </summary>
internal static class InitializerProof
{
    // Whether every initializer of `member` is made only of syntax that RunsNoCode can
    // accept once bound, so binding it may prove it. A call, `new`, `[]` or an
    // interpolated string runs code whatever the types, and is not worth binding.
    internal static bool MayBeProvable(
        MemberDeclarationSyntax member)
    {
        var initializers
            = Initializers(
                member)
                .ToList();

        return initializers.Count > 0
            && initializers
                .All(initializer => IsProvableSyntax(initializer.Value));
    }

    // Whether `expression` is made only of what RunsNoCode can accept once bound: names
    // and member accesses (a constant, an enum member, a member of a built-in type),
    // literals, `default`, `typeof`, `sizeof`, `nameof`, lambdas (whose bodies do not
    // run), `!`, parentheses, `checked`, operators, casts, the conditional operator and
    // arrays.
    private static bool IsProvableSyntax(
        ExpressionSyntax expression)
        => expression
            .DescendantNodesAndSelf(
                node => node is not AnonymousFunctionExpressionSyntax)
            .OfType<ExpressionSyntax>()
            .All(
                node =>
                    node switch
                    {
                        TypeSyntax
                            or LiteralExpressionSyntax
                            or DefaultExpressionSyntax
                            or TypeOfExpressionSyntax
                            or SizeOfExpressionSyntax
                            or AnonymousFunctionExpressionSyntax
                            or ParenthesizedExpressionSyntax
                            or CheckedExpressionSyntax
                            or BinaryExpressionSyntax
                            or ConditionalExpressionSyntax
                            or CastExpressionSyntax
                            or ArrayCreationExpressionSyntax
                            or ImplicitArrayCreationExpressionSyntax
                            or OmittedArraySizeExpressionSyntax => true,
                        MemberAccessExpressionSyntax access =>
                            access
                                .IsKind(
                                    SyntaxKind.SimpleMemberAccessExpression),
                        InitializerExpressionSyntax initializer =>
                            initializer
                                .IsKind(
                                    SyntaxKind.ArrayInitializerExpression),
                        PostfixUnaryExpressionSyntax postfix =>
                            postfix
                                .IsKind(
                                    SyntaxKind.SuppressNullableWarningExpression),
                        PrefixUnaryExpressionSyntax prefix => prefix
                            .Kind() is SyntaxKind.UnaryPlusExpression
                                or SyntaxKind.UnaryMinusExpression
                                or SyntaxKind.BitwiseNotExpression
                                or SyntaxKind.LogicalNotExpression,
                        InvocationExpressionSyntax
                        {
                            Expression: IdentifierNameSyntax
                            {
                                Identifier.ValueText: "nameof"
                            }
                        } => true,
                        _ => false,
                    });

    // Whether every initializer of `member`, bound by `semanticModel`, runs no code: no
    // call, constructor, property, user-defined operator or conversion, and no read of
    // another type's member but a constant or a member of a built-in type. A value or a
    // type the compilation cannot resolve proves nothing.
    internal static bool RunsNoCode(
        SemanticModel semanticModel,
        MemberDeclarationSyntax member,
        CancellationToken cancellationToken = default)
    {
        var initializers
            = Initializers(
                member)
                .ToList();

        return initializers.Count > 0
            && initializers
                .All(
                    initializer =>
                        semanticModel
                            .GetOperation(
                                initializer,
                                cancellationToken) is ISymbolInitializerOperation
                        {
                            Value: { } value
                        }
                        && RunsNoCode(
                            value));
    }

    private static IEnumerable<EqualsValueClauseSyntax> Initializers(
        MemberDeclarationSyntax member)
        => member switch
        {
            BaseFieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Select(variable => variable.Initializer)
                    .OfType<EqualsValueClauseSyntax>(),
            PropertyDeclarationSyntax
            {
                Initializer: { } initializer
            } => [
                initializer
            ],
            _ => [],
        };

    private static bool RunsNoCode(
        IOperation operation)
    {
        if (operation
                .Type is
            {
                TypeKind: TypeKind.Error
            })
        {
            return false;
        }

        // A user-defined conversion is a call, whatever it converts.
        if (operation is IConversionOperation conversion
            && (conversion.Conversion.IsUserDefined || conversion.OperatorMethod is not null))
        {
            return false;
        }

        // A constant is computed by the compiler: a literal, `null`, `nameof`, an enum
        // member, a `const` field of any type, or operators over those.
        if (operation.ConstantValue.HasValue)
        {
            return true;
        }

        return operation switch
        {
            IDefaultValueOperation
                or ITypeOfOperation
                or ISizeOfOperation
                or IAnonymousFunctionOperation => true,
            // Making a delegate from a lambda runs none of its body.
            IDelegateCreationOperation
            {
                Target: IAnonymousFunctionOperation
            } => true,
            IConversionOperation languageConversion => RunsNoCode(
                languageConversion.Operand),
            IUnaryOperation unary =>
                unary
                    .OperatorMethod is null
                && RunsNoCode(
                    unary.Operand),
            IBinaryOperation binary =>
                binary
                    .OperatorMethod is null
                && RunsNoCode(
                    binary.LeftOperand)
                && RunsNoCode(
                    binary.RightOperand),
            IConditionalOperation
            {
                WhenFalse: { } whenFalse
            } conditional =>
                RunsNoCode(
                    conditional.Condition)
                && RunsNoCode(
                    conditional.WhenTrue)
                && RunsNoCode(
                    whenFalse),
            IArrayCreationOperation array =>
                array
                    .DimensionSizes
                    .All(
                        RunsNoCode)
                && (array.Initializer is null || RunsNoCode(array.Initializer)),
            IArrayInitializerOperation arrayInitializer =>
                arrayInitializer
                    .ElementValues
                    .All(
                        RunsNoCode),
            // A static field of a built-in type (`string.Empty`): reading another type's
            // static field can run that type's static constructor, which for a built-in
            // type is the runtime's own.
            IFieldReferenceOperation
            {
                Instance: null
            } field => IsBuiltIn(
                field
                    .Field
                    .ContainingType),
            _ => false,
        };
    }

    // The types C# names with a keyword.
    private static bool IsBuiltIn(
        INamedTypeSymbol type)
        => type
            .SpecialType is SpecialType.System_Object
                or SpecialType.System_Boolean
                or SpecialType.System_Char
                or SpecialType.System_SByte
                or SpecialType.System_Byte
                or SpecialType.System_Int16
                or SpecialType.System_UInt16
                or SpecialType.System_Int32
                or SpecialType.System_UInt32
                or SpecialType.System_Int64
                or SpecialType.System_UInt64
                or SpecialType.System_Decimal
                or SpecialType.System_Single
                or SpecialType.System_Double
                or SpecialType.System_String
                or SpecialType.System_IntPtr
                or SpecialType.System_UIntPtr;
}
