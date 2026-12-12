using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TypeReferenceVisitor.Build"/>: a type that fits renders the text
/// <see cref="TypeReferenceVisitor.Render"/> gives, whatever its shape, and a generic list
/// in a qualified, nullable or array type chops when its line does not fit.
/// </summary>
public class TypeReferenceVisitorBuildTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        """System.Collections.Generic.Dictionary<IAccessGroupAssociationRepository, AccessGroupRow>""",
        "System.Collections.Generic.Dictionary<\n    IAccessGroupAssociationRepository,\n    AccessGroupRow>")]
    [InlineData(
        """Dictionary<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithName>?""",
        "Dictionary<\n    IAccessGroupAssociationRepository,\n    AccessGroupAssociationRowWithName>?")]
    [InlineData(
        """Dictionary<IAccessGroupAssociationRepository, AccessGroupAssociationRowWithName>[]""",
        "Dictionary<\n    IAccessGroupAssociationRepository,\n    AccessGroupAssociationRowWithName>[]")]
    public void A_List_In_A_Qualified_Nullable_Or_Array_Type_Chops_When_It_Does_Not_Fit(
        string type,
        string expected)
    {
        Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        TypeReferenceVisitor
                            .Build(
                                SyntaxFactory
                                    .ParseTypeName(
                                        type))));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("List<int>")]
    [InlineData("Dictionary<string, List<int>>")]
    [InlineData("System.Collections.Generic.Dictionary<string,int>")]
    [InlineData("global::System.Func<int, string>")]
    [InlineData("Dictionary<string, int>?")]
    [InlineData("Dictionary<string, int[,]>[]")]
    [InlineData("Outer<int>.Inner<string, long>")]
    [InlineData("(int X, List<string> Y)")]
    [InlineData("Dictionary<,>")]
    public void A_Type_That_Fits_Renders_As_Its_Text(
        string type)
    {
        var syntax
            = SyntaxFactory
                .ParseTypeName(
                    type);

        Assert
            .Equal(
                TypeReferenceVisitor
                    .Render(
                        syntax),
                _renderer
                    .Render(
                        TypeReferenceVisitor
                            .Build(
                                syntax)));
    }
}
