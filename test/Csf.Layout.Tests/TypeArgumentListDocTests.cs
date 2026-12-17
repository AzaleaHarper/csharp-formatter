using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TypeArgumentListDoc"/>: a generic type argument list in a type fits
/// or chops (spec § 3), one argument per line one level in, the closing <c>&gt;</c> on the
/// last argument's line; a list nested in an argument chops in its turn. Each case builds
/// <c>Name&lt;...&gt;</c> as a type (<see cref="TypeReferenceVisitor.Build"/>) and renders it
/// before <c>()</c>, which stands for what follows it on its line. A generic method call's
/// list never chops.
/// </summary>
public class TypeArgumentListDocTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Generic_Calls_List_Stays_On_Its_Line_However_Long()
    {
        // Her ruling, 2026-12-12: "Every generic call".
        Assert
            .Equal(
                """Resolve<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithALongName>()""",
                _renderer
                    .Render(
                        ExpressionVisitor
                            .Build(
                                SyntaxFactory
                                    .ParseExpression(
                                        """Resolve<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithALongName>()"""))));
    }

    [Fact]
    public void A_List_Of_One_Keeps_Its_Line_And_A_List_Nested_In_It_Chops()
    {
        Assert
            .Equal(
                "Resolve<Outer<\n    IAccessGroupAssociationRepository,\n    AccessGroupAssociationRowName>>()",
                Render(
                    """Resolve<Outer<IAccessGroupAssociationRepository, AccessGroupAssociationRowName>>()"""));
    }

    [Fact]
    public void A_List_Of_One_Type_Stays_On_Its_Line_However_Long()
    {
        // Her rulings, 2026-12-12: "Chop 2+ items only", and "Hmm no one line".
        Assert
            .Equal(
                """Resolve<IAccessGroupAssociationRepositoryWithAVeryLongNameThatRunsPastEightyColumns>()""",
                Render(
                    """Resolve<IAccessGroupAssociationRepositoryWithAVeryLongNameThatRunsPastEightyColumns>()"""));
    }

    [Fact]
    public void A_List_That_Fits_Stays_On_One_Line()
    {
        Assert
            .Equal(
                "Resolve<IRepository, Row>()",
                Render(
                    "Resolve<IRepository, Row>()"));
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

    [Fact]
    public void A_Nested_List_Chops_Only_When_Its_Own_Line_Still_Does_Not_Fit()
    {
        Assert
            .Equal(
                "Resolve<\n    Outer<IAccessGroupAssociationRepository, AccessGroupAssociationRowName>,\n    Row>()",
                Render(
                    """Resolve<Outer<IAccessGroupAssociationRepository, AccessGroupAssociationRowName>, Row>()"""));

        Assert
            .Equal(
                "Resolve<\n    Outer<\n        IAccessGroupAssociationRepository,\n        AccessGroupAssociationRowWithALongName>,\n    Row>()",
                Render(
                    """Resolve<Outer<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithALongName>, Row>()"""));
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
                        TypeReferenceVisitor
                            .Build(
                                (TypeSyntax)syntax
                                    .Expression),
                        new DocText(
                            "()"),
                    ]));
    }

    [Theory]
    [InlineData("Dictionary<,>")]
    [InlineData("""Resolve<IAccessGroupAssociationRepository, /* row */ AccessGroupAssociationRowName>""")]
    public void An_Omitted_Argument_Or_A_Comment_Keeps_The_List_As_Written(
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
                        generic
                            .TypeArgumentList));
    }
}
