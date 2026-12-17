using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BaseListVisitor"/>. Spec § 6 — inheritance list always
/// chops: <c>:</c> on its own line at +4, continuation items at +4 as well
/// (aligned with the <c>:</c>). Plan 2 / Task 20.
/// </summary>
public class BaseListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData(
        "public class C : IA, // note\n    IB { }",
        "public class C\n    : IA, // note\n    IB { }\n")]
    [InlineData(
        "public class C : IA,\n    // note\n    IB { }",
        "public class C\n    : IA,\n    // note\n    IB { }\n")]
    [InlineData(
        "public class C : IA, IB // note\n{ }",
        "public class C\n    : IA,\n    IB // note\n{\n}\n")]
    [InlineData(
        "public class C\n    // note\n    : IA { }",
        "public class C\n    // note\n    : IA { }\n")]
    [InlineData(
        "public class G<T, U>\n    where T : class // note\n    where U : struct { }",
        "public class G<T, U>\n    where T : class // note\n    where U : struct { }\n")]
    [InlineData(
        "public class G<T, U>\n    where T : class\n    // note\n    where U : struct { }",
        "public class G<T, U>\n    where T : class\n    // note\n    where U : struct { }\n")]
    [InlineData(
        "public class G<T>\n    where T : class // note\n{ }",
        "public class G<T>\n    where T : class // note\n{\n}\n")]
    public void Comment_In_Base_List_Or_Constraints_Stays_In_Place(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));

    [Fact]
    public void Empty_Or_Missing_Renders_Nothing()
    {
        Assert
            .Equal(
                "",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                null)));
    }

    [Fact]
    public void Generic_Base_With_Multiple_Args_Preserves_Inline()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    """class C : Dictionary<string, int> { }""")!;

        Assert
            .Equal(
                "\n    : Dictionary<string, int>",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                classDeclarationSyntax
                                    .BaseList)));
    }

    [Fact]
    public void Multi_Base_Continuations_Indent_At_Flat_Plus_Four()
    {
        // The `:` line sits at +4; each continuation base sits at the same +4
        // indent, aligned with the `:` — multiple inheritance needs no extra level.
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    """class C : IResult, IEquatable<C> { }""")!;

        Assert
            .Equal(
                "\n    : IResult,\n    IEquatable<C>",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                classDeclarationSyntax
                                    .BaseList)));
    }

    [Fact]
    public void Primary_Constructor_Base_Call_Always_Wraps()
    {
        // A base-type call passing arguments chops its argument list (chop_always),
        // like every other argument list — even for a single argument. The base line
        // sits at +4 and the argument a further +4 (aligned with the open paren's indent).
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    """class C(int a) : B(a) { }""")!;

        Assert
            .Equal(
                "\n    : B(\n        a)",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                classDeclarationSyntax
                                    .BaseList)));
    }

    [Fact]
    public void Single_Base_Type_Chops_To_Own_Line()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    """class C : IDisposable { }""")!;

        Assert
            .Equal(
                "\n    : IDisposable",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                classDeclarationSyntax
                                    .BaseList)));
    }

    [Fact]
    public void Three_Bases_All_Continuations_Aligned()
    {
        var classDeclarationSyntax
            = (ClassDeclarationSyntax)SyntaxFactory
                .ParseMemberDeclaration(
                    """class C : A, B, C { }""")!;

        Assert
            .Equal(
                "\n    : A,\n    B,\n    C",
                _renderer
                    .Render(
                        BaseListVisitor
                            .Build(
                                classDeclarationSyntax
                                    .BaseList)));
    }
}
