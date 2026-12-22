using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="QueryExpressionVisitor"/>: a query csf keeps puts <c>from</c> on
/// its first line and every later clause on a line of its own one level in, an <c>into</c>
/// continuation's clauses at that same level, clause values laid out as anywhere (spec § 3).
/// </summary>
public class QueryExpressionVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Clause_Value_With_Parts_Breaks_From_The_Clause_Line()
    {
        // The three-operand chain and the two-argument call break as they would anywhere,
        // one level past the clause's line; the pair stays whole.
        Assert.Equal(
            "from o in orders\n    where o.Ok\n        && o.Count > 1\n        && o.IsOpen\n    where o.Count > 1\n    select Make(\n        o,\n        1)",
            Render(
                "from o in orders where o.Ok && o.Count > 1 && o.IsOpen where o.Count > 1 select Make(o, 1)"));
    }

    [Fact]
    public void A_Comment_After_A_Clause_Stays_On_Its_Line_And_One_Between_Clauses_Keeps_Its_Own()
    {
        Assert.Equal(
            "from o in orders /* why */\n    where o.Ok // open\n    // chosen\n    select o",
            Render(
                "from o in orders /* why */ where o.Ok // open\n// chosen\nselect o"));
    }

    [Fact]
    public void A_Comment_After_An_Into_Identifier_Stays_On_Its_Line()
    {
        Assert.Equal(
            "from o in orders\n    group o by o.Kind into g // per kind\n    select g",
            Render(
                "from o in orders group o by o.Kind into g // per kind\nselect g"));
    }

    [Fact]
    public void A_Comment_Inside_A_Clause_Outside_Its_Values_Keeps_The_Text()
    {
        // Spec § 3, exception 7: the rebuilt form has no place for a comment between a clause's
        // parts, so the query keeps its normalized text, the comment inside it.
        var rendered
            = Render(
                "from o in orders join l in lines /* why */ on o.Id equals l.OrderId select o");

        Assert.Contains(
            "lines /* why */ on",
            rendered);

        Assert.StartsWith(
            "from o in orders",
            rendered);
    }

    [Fact]
    public void A_Select_Into_Continuation_Stays_At_The_Clauses_Level()
    {
        Assert.Equal(
            "from o in orders\n    select o.Id into id\n    where id > 0\n    select id",
            Render(
                "from o in orders select o.Id into id where id > 0 select id"));
    }

    [Fact]
    public void An_Into_Continuations_Clause_Value_Breaks_From_Its_Clause_Line()
    {
        // `g.Any()` is an atom (spec § 3); `g.Any(x => x.Ok)` is a one-link chain with an
        // argument and breaks as it would anywhere (spec § 4), one level past the clause's
        // line, the clause itself at the level of the clauses before `into`; its lone
        // lambda has an atom body and stays beside `(` (§ 3, exception 9).
        Assert.Equal(
            "from o in orders\n    group o by o.Kind into g\n    where g.Any()\n    where g\n        .Any(x => x.Ok)\n    select g.Key",
            Render(
                "from o in orders group o by o.Kind into g where g.Any() where g.Any(x => x.Ok) select g.Key"));
    }

    [Theory]
    [InlineData(
        "from o in orders where o.Ok select o",
        "from o in orders\n    where o.Ok\n    select o")]
    [InlineData(
        "from int o in orders select o",
        "from int o in orders\n    select o")]
    [InlineData(
        "from o in orders join l in lines on o.Id equals l.OrderId select l",
        "from o in orders\n    join l in lines on o.Id equals l.OrderId\n    select l")]
    [InlineData(
        "from o in orders join l in lines on o.Id equals l.OrderId into ls select ls",
        "from o in orders\n    join l in lines on o.Id equals l.OrderId into ls\n    select ls")]
    [InlineData(
        "from o in orders let n = o.Name select n",
        "from o in orders\n    let n = o.Name\n    select n")]
    [InlineData(
        "from o in orders from l in o.Lines select l",
        "from o in orders\n    from l in o.Lines\n    select l")]
    [InlineData(
        "from o in orders orderby o.Id descending select o",
        "from o in orders\n    orderby o.Id descending\n    select o")]
    [InlineData(
        "from o in orders group o by o.Kind",
        "from o in orders\n    group o by o.Kind")]
    public void Every_Later_Clause_Starts_A_Line_One_Level_In(
        string source,
        string expected)
    {
        Assert.Equal(
            expected,
            Render(
                source));
    }

    [Fact]
    public void Several_Orderby_Keys_Go_One_Per_Line()
    {
        Assert.Equal(
            "from o in orders\n    orderby o.Id descending,\n        o.Name,\n        o.Count ascending\n    select o",
            Render(
                "from o in orders orderby o.Id descending, o.Name, o.Count ascending select o"));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                QueryExpressionVisitor.Build(
                    (QueryExpressionSyntax)SyntaxFactory.ParseExpression(
                        source)));
}
