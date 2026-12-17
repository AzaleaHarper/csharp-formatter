using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="LiftedLocalScope"/> — the scope-collision check shared by the
/// rewriters that lift a statement subtree into an enclosing block (<c>invert_if</c>,
/// <c>redundant_else</c>). Lifting puts the locals the subtree declares into the block's scope,
/// so a same-named local already declared there (a sibling: CS0128; a nested scope: CS0136)
/// means the lift would not compile and must be declined.
/// </summary>
public sealed class LiftedLocalScopeTests
{
    [Fact]
    public void A_Catch_Without_A_Variable_Declares_No_Name()
    {
        Assert
            .Empty(
                LiftedLocalScope
                    .DeclaredLocalNames(
                        BlockOf(
                            "try { } catch (System.Exception) { }")));
    }

    [Fact]
    public void A_Field_Is_Not_A_Local()
    {
        // The walk is over a statement subtree; a type's members are never in it. Here the
        // block mentions the field but declares nothing.
        Assert
            .Empty(
                LiftedLocalScope
                    .DeclaredLocalNames(
                        BlockOf(
                            "_field = 1;")));
    }

    [Fact]
    public void A_Local_Nested_Deep_In_The_Lifted_Subtree_Collides()
    {
        // The lifted subtree is walked to its leaves: a declaration inside a nested block of the
        // if body still enters the destination scope's reach.
        Assert
            .True(
                LiftingTheIfBodyCollides(
                    "var x = 1; if (c) { while (c) { var x = 2; } }"));
    }

    [Fact]
    public void Collides_With_Sees_A_Name_In_Any_Destination_Subtree()
    {
        var statements
            = StatementsOf(
                "var a = 1; var b = 2; { var x = 3; }");

        var lifted
            = StatementsOf(
                "var x = 4;");

        Assert
            .True(
                LiftedLocalScope
                    .CollidesWith(
                        statements,
                        lifted[0]));

        Assert
            .False(
                LiftedLocalScope
                    .CollidesWith(
                        statements
                            .Take(
                                2),
                        lifted[0]));
    }

    private static List<StatementSyntax> StatementsOf(
        string statements)
        => BlockOf(
            statements)
            .Statements
            .ToList();

    [Fact]
    public void Collision_Is_By_Name_Not_By_Type()
    {
        Assert
            .True(
                LiftingTheIfBodyCollides(
                    "string x = null; if (c) { int x = 2; }"));
    }

    [Fact]
    public void Declared_Local_Names_Cover_Every_Declaration_Form()
    {
        var block
            = BlockOf(
                """
                try { } catch (System.Exception caught) { }
                foreach (var element in xs) { }
                void Local() { }
                if (o is int pattern) { }
                M(out var outVar);
                var declared = 1;
                var (first, second) = (1, 2);
                """);

        Assert
            .Equal(
                [
                    "caught",
                    "element",
                    "Local",
                    "pattern",
                    "outVar",
                    "declared",
                    "first",
                    "second"
                ],
                LiftedLocalScope
                    .DeclaredLocalNames(
                        block));
    }

    [Fact]
    public void Lifting_A_Local_Named_Like_A_Local_Declared_After_The_Lift_Collides()
    {
        // The clash is scope-wide, not order-dependent: a later sibling counts too.
        Assert
            .True(
                LiftingTheIfBodyCollides(
                    "if (c) { var x = 2; } var x = 1;"));
    }

    [Fact]
    public void Lifting_A_Local_Named_Like_A_Local_Of_A_Nested_Scope_Collides()
    {
        // `x` is the foreach variable of a sibling statement; lifting the if body's `x` into the
        // block makes the foreach's `x` shadow it: CS0136.
        Assert
            .True(
                LiftingTheIfBodyCollides(
                    "foreach (var x in xs) { } if (c) { var x = 2; }"));
    }

    [Fact]
    public void Lifting_A_Local_Named_Like_A_Sibling_Local_Collides()
    {
        // `x` is declared by a sibling statement of the if; lifting the if body's `x` beside it
        // is CS0128.
        Assert
            .True(
                LiftingTheIfBodyCollides(
                    "var x = 1; if (c) { var x = 2; }"));
    }

    [Fact]
    public void Lifting_A_Local_With_An_Unshared_Name_Does_Not_Collide()
    {
        Assert
            .False(
                LiftingTheIfBodyCollides(
                    "var y = 1; if (c) { var x = 2; }"));
    }

    [Fact]
    public void Lifting_A_Subtree_That_Declares_No_Local_Does_Not_Collide()
    {
        Assert
            .False(
                LiftingTheIfBodyCollides(
                    "var x = 1; if (c) { Run(x); }"));
    }

    [Fact]
    public void The_Excluded_Statement_Does_Not_Count_Against_The_Lift()
    {
        // The if is the statement the lift replaces: the `x` of ITS else branch is a sibling of
        // the lifted then-body today and goes away with the lift, so it is no collision.
        Assert
            .False(
                LiftingTheIfBodyCollides(
                    "if (c) { var x = 1; } else { var x = 2; }"));
    }

    // The invert_if shape: the method block is the destination, the if is the statement the
    // lift replaces, and the if's then-block is what is lifted.
    private static bool LiftingTheIfBodyCollides(
        string statements)
    {
        var block
            = BlockOf(
                statements);

        var ifStatement
            = block
                .Statements
                .OfType<IfStatementSyntax>()
                .Single();

        return LiftedLocalScope
            .LiftingCollides(
                block,
                ifStatement,
                ifStatement
                    .Statement);
    }

    private static BlockSyntax BlockOf(
        string statements)
        => CSharpSyntaxTree
            .ParseText(
                "class C { void M() { "
                    + statements
                    + " } }")
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single()
            .Body!;
}
