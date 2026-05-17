using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BaseListVisitor"/>. Spec § 4.6 — inheritance list always
/// chops: <c>:</c> on its own line at +4, continuation items at +6 (visually
/// aligned with the first base name). Plan 2 / Task 20.
/// </summary>
public class BaseListVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Empty_Or_Missing_Renders_Nothing()
    {
        Assert.Equal("", _renderer.Render(BaseListVisitor.Build(null)));
    }

    [Fact]
    public void Single_Base_Type_Chops_To_Own_Line()
    {
        var classDeclarationSyntax = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("class C : IDisposable { }")!;
        Assert.Equal("\n    : IDisposable", _renderer.Render(BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Multi_Base_Continuations_Indent_At_Flat_Plus_Eight()
    {
        // The `:` line sits at +4; each continuation base sits a flat one-level (+4)
        // indent past it — column +8, a whole multiple of 4.
        var classDeclarationSyntax = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("class C : IResult, IEquatable<C> { }")!;
        Assert.Equal("\n    : IResult,\n        IEquatable<C>", _renderer.Render(BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Three_Bases_All_Continuations_Aligned()
    {
        var classDeclarationSyntax = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("class C : A, B, C { }")!;
        Assert.Equal("\n    : A,\n        B,\n        C", _renderer.Render(BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }

    [Fact]
    public void Generic_Base_With_Multiple_Args_Preserves_Inline()
    {
        var classDeclarationSyntax = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("class C : Dictionary<string, int> { }")!;
        Assert.Equal("\n    : Dictionary<string, int>", _renderer.Render(BaseListVisitor.Build(classDeclarationSyntax.BaseList)));
    }
}
