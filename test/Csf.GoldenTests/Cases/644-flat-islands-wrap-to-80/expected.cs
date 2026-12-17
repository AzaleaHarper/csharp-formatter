namespace Sample;

// Code a position keeps on one line stays there while the line fits, and otherwise breaks
// where csf breaks the same code elsewhere (wrap to 80): a condition, an operand of a
// chopped condition, an expression body, a property initializer, a `when` clause or filter,
// `yield return`, a foreach collection, a using or lock header, and a `throw` or `ref`
// expression. A line that fits is unchanged, and so is one holding a comment. After a
// `when` clause that broke, a result that breaks too goes on its own line.
public sealed class Positions
{
    public int Body
        => ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilon);

    public int ShortBody
        => Compute(
            alphaValue);

    public static int Total { get; }
        = ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue);

    public static int ShortTotal { get; }
        = Compute(
            alphaValue);

    public int Lambda()
        => Run(
            () => ComputeEverything(
                alphaValue,
                betaValue,
                gammaValue,
                delta));

    public async Task<int> Statements(
        int count,
        Node node)
    {
        if (ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue))
        {
            return 1;
        }

        if (Compute(
            alphaValue,
            betaValue))
        {
            return 2;
        }

        while (ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue))
        {
            count++;
        }

        if (first
            && ComputeEverything(
                alphaValue,
                betaValue,
                gammaValue,
                deltaValue,
                epsilon))
        {
            return 3;
        }

        if (ComputeEverything(
            alphaValue,
            /* why */ betaValue,
            gammaValue,
            deltaValue,
            epsilonValue))
        {
            return 4;
        }

        foreach (var item in ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            e))
        {
            count++;
        }

        foreach (var (key, value) in ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            delta))
        {
            count++;
        }

        using (var scope
            = CreateScope(
                alphaValue,
                betaValue,
                gammaValue,
                deltaValue,
                epsilonValue))
        {
            count++;
        }

        using (BeginScope(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue,
            zetaValue))
        {
            count++;
        }

        lock (ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue,
            zeta))
        {
            count++;
        }

        try
        {
            count++;
        }
        catch (Exception exception)
        when (IsTransient(
            exception,
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilon))
        {
            count--;
        }

        switch (node)
        {
            case Leaf leaf
                when MatchesEverything(
                    leaf,
                    alphaValue,
                    betaValue,
                    gammaValue,
                    deltaValue):
            {
                return 5;
            }
            case Branch branch
                when Matches(
                    branch):
            {
                return 6;
            }
        }

        var kind
            = node switch
            {
                Leaf leaf
                    when MatchesEverything(
                        leaf,
                        alphaValue,
                        betaValue,
                        gammaValue,
                        deltaValue)
                    => 1,
                Leaf => 2,
                Branch branch
                    when MatchesEverything(
                        branch,
                        alphaValue,
                        betaValue,
                        gammaValue)
                    => Combine(
                        branch,
                        alphaValue),
                _ => throw new InvalidOperationException(
                    $"Unexpected node {node.Kind} in {node.Parent}"),
            };

        var name
            = value
            ?? throw new InvalidOperationException(
                "A long message that runs past the limit");

        ref var slot
            = ref GetValueRefOrAddDefault(
                dictionary,
                key,
                out var exists,
                alphaValue,
                beta);

        return kind;
    }

    public IEnumerable<int> Yields()
    {
        yield return ComputeEverything(
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue);

        yield return Compute(
            alphaValue,
            betaValue);
    }
}
