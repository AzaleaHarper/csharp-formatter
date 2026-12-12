using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TypeArgumentListDoc"/>: a generic type argument list fits or
/// chops (spec § 4.3), one argument per line one level in, the closing <c>&gt;</c> on the
/// last argument's line.
/// </summary>
public class TypeArgumentListDocTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_List_That_Fits_Stays_On_One_Line()
    {
        Assert
            .Equal(
                "Resolve<IRepository, Row>()",
                Render(
                    "Resolve<IRepository, Row>()"));
    }

    private string Render(
        string invocation)
    {
        var syntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    invocation);

        return _renderer
            .Render(
                new DocConcat(
                    [
                        ExpressionVisitor
                            .BuildSimpleName(
                                (SimpleNameSyntax)syntax
                                    .Expression),
                        new DocText(
                            "()"),
                    ]));
    }

    [Fact]
    public void A_List_Too_Long_For_Its_Line_Chops_One_Argument_Per_Line()
    {
        Assert
            .Equal(
                "Resolve<\n    IAccessGroupAssociationRepository,\n    AccessGroupAssociationRowWithALongName>()",
                Render(
                    """Resolve<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithALongName>()"""));
    }

    [Theory]
    [InlineData("""Resolve<IAccessGroupAssociationRepositoryWithAVeryLongNameThatRunsPastEightyColumns>""")]
    [InlineData("Dictionary<,>")]
    [InlineData("""Resolve<IAccessGroupAssociationRepository, /* row */ AccessGroupAssociationRowName>""")]
    public void One_Argument_An_Omitted_Argument_Or_A_Comment_Keeps_The_List_As_Written(
        string name)
    {
        var generic
            = (GenericNameSyntax)SyntaxFactory
                .ParseExpression(
                    name);

        Assert
            .False(
                TypeArgumentListDoc
                    .CanChop(
                        generic.TypeArgumentList));
    }
}
