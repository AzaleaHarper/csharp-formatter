using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the two object-creation expressions:
/// <list type="bullet">
///   <item><see cref="ObjectCreationExpressionSyntax"/> — <c>new Type(args) { init }</c>.</item>
///   <item><see cref="ImplicitObjectCreationExpressionSyntax"/> — <c>new(args) { init }</c>.</item>
/// </list>
/// Spec § 4.3 (chop_always argument list when ≥ 1 arg; empty <c>()</c> inline),
/// § 4.6 (object-initializer brace block chops when ≥ 1 element). Plan 2 /
/// Task 17.
/// </summary>
/// <remarks>
/// The argument list and initializer are both optional and independent. A bare
/// <c>new Type()</c> renders inline; <c>new Type</c> with no <c>()</c> at all
/// (only a brace initializer) renders as <c>new Type</c> + initializer block.
/// The rendered <c>Type</c> goes through
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> — generic-type layout
/// is Task 20's problem. Argument list and initializer delegate to their
/// dedicated visitors so chop rules fire identically wherever those nodes appear.
/// </remarks>
internal static class ObjectCreationVisitor
{
    public static Doc Build(
        BaseObjectCreationExpressionSyntax creation)
    {
        List<Doc> docList
            = new(
                3)
            {
                new DocText(
                    HeaderText(
                        creation))
            };

        AppendArgumentList(
            creation.ArgumentList,
            docList);

        AppendInitializer(
            docList,
            creation.Initializer);

        return new DocConcat(
            docList);
    }

    private static string HeaderText(
        BaseObjectCreationExpressionSyntax creation)
        => creation switch
        {
            // `new Type` for explicit, `new` for implicit (the `(args)` is the
            // argument list, never glued to the keyword).
            ImplicitObjectCreationExpressionSyntax => "new",
            ObjectCreationExpressionSyntax explicitCreation =>
                $"new {explicitCreation
                    .Type
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .Trim()}",
            _ =>
                throw new NotImplementedException(
                    $"object creation kind {creation.GetType().Name} is not supported"),
        };

    private static void AppendArgumentList(
        ArgumentListSyntax? argumentList,
        List<Doc> docList)
    {
        if (argumentList is null)
        {
            return;
        }

        docList
            .Add(
                ArgumentListVisitor
                    .Build(
                        argumentList));
    }

    private static void AppendInitializer(
        List<Doc> docList,
        InitializerExpressionSyntax? initializer)
    {
        if (initializer is null)
        {
            return;
        }

        docList
            .Add(
                InitializerVisitor
                    .Build(
                        initializer));
    }
}
