using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="AssignmentVisitor"/>. Spec § 4.9 — single space around the
/// assignment operator. Plan 2 / Task 16.
/// </summary>
public class AssignmentVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Compound_Plus_Equals_Renders_Inline()
    {
        var assignmentExpressionSyntax
            = (AssignmentExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """count += 1""");

        Assert
            .Equal(
                "count += 1",
                _renderer
                    .Render(
                        AssignmentVisitor
                            .Build(
                                assignmentExpressionSyntax)));
    }

    [Fact]
    public void Member_Access_Lhs_Recurses_Through_Dispatcher()
    {
        // `State` is an upper-case identifier — treated as a type by the casing
        // heuristic, so `State.x` stays inline and the test isolates the dispatcher
        // wiring for the assignment LHS.
        var assignmentExpressionSyntax
            = (AssignmentExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """State.x = 1""");

        Assert
            .Equal(
                "State.x = 1",
                _renderer
                    .Render(
                        AssignmentVisitor
                            .Build(
                                assignmentExpressionSyntax)));
    }

    [Fact]
    public void Null_Coalesce_Assignment_Renders_Inline()
    {
        var assignmentExpressionSyntax
            = (AssignmentExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """value ??= fallback""");

        Assert
            .Equal(
                "value ??= fallback",
                _renderer
                    .Render(
                        AssignmentVisitor
                            .Build(
                                assignmentExpressionSyntax)));
    }

    [Fact]
    public void Simple_Assignment_Has_Spaces_Around_Equals()
    {
        var assignmentExpressionSyntax
            = (AssignmentExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    """x = 1""");

        Assert
            .Equal(
                "x = 1",
                _renderer
                    .Render(
                        AssignmentVisitor
                            .Build(
                                assignmentExpressionSyntax)));
    }
}
