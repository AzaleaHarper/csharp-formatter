using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class LinqQueryToMethodRewriterTests
{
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
                syntaxTree.GetRoot())
            .ToFullString();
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
}
