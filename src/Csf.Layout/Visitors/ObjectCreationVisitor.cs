using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for <c>new Type(args) { init }</c> and target-typed <c>new(args) { init }</c>;
/// the argument list and the initializer each chop one item per line (spec § 3).
/// </summary>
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
            creation
                .ArgumentList,
            docList);

        AppendInitializer(
            docList,
            creation
                .Initializer);

        return new DocConcat(
            docList);
    }

    private static string HeaderText(
        BaseObjectCreationExpressionSyntax creation)
        => creation switch
        {
            ImplicitObjectCreationExpressionSyntax => "new",
            ObjectCreationExpressionSyntax explicitCreation => $"new {NormalizedText
                .FlatText(
                    explicitCreation
                        .Type)}",
            _ => throw new NotImplementedException(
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
