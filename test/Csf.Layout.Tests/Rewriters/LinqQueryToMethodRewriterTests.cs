using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class LinqQueryToMethodRewriterTests
{
    [Fact]
    public void Drops_An_Identity_Select_After_A_Where_And_Computes_The_Same()
    {
        var source
            = Probe(
                """var numbers = new List<int> { 1, 2, 3 }; var query = from x in numbers where x > 1 select x; return string.Join(",", query);""");

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                "2,3",
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                "2,3",
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                "var query = numbers.Where(",
                rewritten);

        Assert
            .DoesNotContain(
                "select",
                rewritten);
    }

    [Theory]
    [InlineData(
        """var numbers = new List<int> { 1, 2, 3 }; var query = from item in numbers select item; return (query is List<int>) + " " + string.Join(",", query);""",
        "False 1,2,3",
        "from item in numbers select item")]
    [InlineData(
        """var numbers = new List<int> { 1, 2, 3 }; var query = from int item in numbers select item; return (query is List<int>) + " " + string.Join(",", query);""",
        "False 1,2,3",
        "from int item in numbers select item")]
    [InlineData(
        """long[] numbers = { 1, 2 }; var query = from int item in numbers select item; return string.Join(",", query);""",
        "threw InvalidCastException",
        "from int item in numbers select item")]
    [InlineData(
        """object[] boxes = { 1, 2, 3 }; var query = from int item in boxes where item > 1 select item; return string.Join(",", query.Select(item => item * 10));""",
        "20,30",
        "from int item in boxes where item > 1 select item")]
    public void Keeps_A_Query_Its_Method_Form_Would_Not_Compute(
        string body,
        string expected,
        string kept)
    {
        // `from x in e select x` is `e.Select(x => x)`, a new sequence, not e itself; a typed
        // range variable `from T x in e` reads `e.Cast<T>()`, which the method form lost.
        var source
            = Probe(
                body);

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                kept,
                rewritten);
    }

    [Fact]
    public void Keeps_A_Verbatim_Range_Variable_Verbatim()
    {
        // The lambda's parameter is the range variable's own token: a token rebuilt from its
        // value text read `class`, which does not parse (audit RF1, 2026-12-13).
        var source
            = Probe(
                """var numbers = new List<int> { 1, 2, 3 }; var query = from @class in numbers where @class > 1 select @class; return string.Join(",", query);""");

        var rewritten
            = Rewrite(
                source);

        Assert
            .Contains(
                "Where(@class",
                rewritten);

        Assert
            .Equal(
                "2,3",
                Executed
                    .Run(
                        rewritten));
    }

    private static string Probe(
        string body)
        => $$"""
            using System.Collections.Generic;
            using System.Linq;
            static class Probe
            {
                public static string Run() { {{body}} }
            }
            """;

    [Fact]
    public void Leaves_Group_By_Query_Alone()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<IGrouping<int, int>> F(IEnumerable<int> xs)
                {
                    return from x in xs group x by x % 2;
                }
            }
            """;

        Assert
            .Contains(
                "group x by",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Query_Carrying_Default_Of_Unconstrained_Type_Parameter_Alone()
    {
        // `default(T)` for an unconstrained T binds T's maybe-null state. The
        // equivalent `.Select(...)` lambda re-runs nullable flow analysis and can
        // surface a warning the query form did not (CS8604), turning a clean build
        // red — so a query carrying such a default keeps its original syntax.
        const string source
            = """
            #nullable enable
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<T> F<T>(IEnumerable<int> xs)
                {
                    return from x in xs select Pick(x, default(T));
                }

                T Pick<T>(int i, T value) => value;
            }
            """;

        Assert
            .Contains(
                "from x in",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Query_With_Into_Continuation_Alone()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs)
                {
                    return from x in xs select x into y where y > 0 select y;
                }
            }
            """;

        Assert
            .Contains(
                "into y",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Query_With_Join_Alone()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs, IEnumerable<int> ys)
                {
                    return from x in xs join y in ys on x equals y select x;
                }
            }
            """;

        Assert
            .Contains(
                "join y in ys",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Query_With_Let_Clause_Alone()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs)
                {
                    return from x in xs let y = x + 1 select x + y;
                }
            }
            """;

        Assert
            .Contains(
                "let y",
                Rewrite(
                    source));
    }

    [Fact]
    public void Leaves_Query_With_Second_From_Alone()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs, IEnumerable<int> ys)
                {
                    return from x in xs from y in ys select x + y;
                }
            }
            """;

        Assert
            .Contains(
                "from y in ys",
                Rewrite(
                    source));
    }

    [Fact]
    public void Omits_Select_When_Projection_Is_Identity()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs)
                {
                    return from x in xs where x > 0 select x;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                ".Where(",
                output);

        Assert
            .DoesNotContain(
                ".Select(",
                output);
    }

    [Fact]
    public void Rewrites_OrderBy_With_Multiple_Keys()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs)
                {
                    return from x in xs orderby x, -x descending select x;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                ".OrderBy(",
                output);

        Assert
            .Contains(
                ".ThenByDescending(",
                output);

        Assert
            .DoesNotContain(
                "orderby",
                output);
    }

    [Fact]
    public void Rewrites_Simple_Where_Select_Query()
    {
        const string source
            = """
            using System.Linq;
            using System.Collections.Generic;

            class C
            {
                IEnumerable<int> F(IEnumerable<int> xs)
                {
                    return from x in xs where x > 0 select x * 2;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert
            .Contains(
                ".Where(",
                output);

        Assert
            .Contains(
                ".Select(",
                output);

        Assert
            .DoesNotContain(
                "from x in xs",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new LinqQueryToMethodRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
