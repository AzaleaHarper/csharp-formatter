// Full-language kitchen sink — exercises every C# construct group and every
// cardinality (0 / 1 / 2+) the formatter must handle. Deliberately unformatted.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static System.Math;
using Text = System.Text;

namespace Csf.Sample.Kitchen;

using System.Globalization;
#region Types
[Flags]
public enum Mode
{
    None = 0,
    Read = 1,
    Write = 2,
}

// Two-member enum (smallest the formatter round-trips; a one-member enum
// currently fails the round-trip check — see Task 24).
public enum Pair
{
    Low,
    High,
}

[Serializable]
[Obsolete]
public delegate int Transformer(
    int input);

public delegate void Noop();

public delegate TResult Combine<T, TResult>(
    T first,
    T second);

public interface IGreeter
{
    string Greet(
        string name);

    void Reset();
}

public interface IMarker { }

public readonly struct PointStruct
{
    public int X;

    public int Y;

    public PointStruct(
        int x,
        int y)
    {
        X
            = x;

        Y
            = y;
    }

    public int Sum()
        => X + Y;
}

public record Tiny(
    int A);

public record Coordinate(
    int X,
    int Y,
    int Z)
{
    public int Magnitude
        => X
        + Y
        + Z;
}
#endregion
[Obsolete]
public sealed class FullSample
    : IGreeter,
    IMarker,
    IDisposable
{
    // TODO: review this banner constant
    public const string Banner
        = "this is a deliberately long banner string literal that comfortably exceeds the eighty column budget";

    private const int Pi
        = 3;

    private static readonly int Tau
        = 6;

    private bool Ready;

    private int _count;

    private int _first;

    private int _second;

    private int _third;

    public FullSample()
    {
        _count
            = 0;
    }

    public FullSample(
        int count)
        : this()
    {
        _count
            = count;
    }

    public FullSample(
        int count,
        int seed)
        : this(
            count)
    {
        _count
            = count + seed;
    }

    public int this[
        int index]
        => index + _count;

    public int this[
        int col,
        int row]
    {
        get
        {
            return row + col;
        }
    }

    public int A { get; set; }

    public int Doubled
        => _count + _count;

    public int Scaled
    {
        [Obsolete]
        get
        {
            return _count * 2;
        }
        private set
        {
            _count
                = value;
        }
    }

    public int Z { get; set; }

    public event EventHandler? Changed;

    private event EventHandler? _internal;

    ~FullSample()
    {
        _count
            = 0;
    }

    public static FullSample operator +(
        FullSample left,
        FullSample right)
        => new FullSample(
            left._count + right._count);

    // Invocation/argument cardinality: 0, 1, 2+ positional / named / mixed.
    public void Calls()
    {
        NoArgs();

        OneArg(
            1);

        ManyArgs(
            1,
            2,
            3);

        ManyArgs(
            x: 1,
            y: 2,
            z: 3);

        ManyArgs(
            1,
            y: 2,
            z: 3);
    }

    // Member-access chains: single vs fluent.
    public string Chains()
    {
        var single
            = new Text.StringBuilder()
                .ToString();

        var fluent
            = new Text.StringBuilder()
                .Append(
                    "a")
                .Append(
                    "b")
                .Append(
                    "c")
                .ToString();

        return $"{single}{fluent}";
    }

    // A switch statement convertible to a switch expression.
    public int Classify(
        int n)
    {
        return n switch
        {
            0 => 100,
            1 => 200,
            _ => 0,
        };
    }

    public string Concatenate(
        string head,
        string tail)
    {
        return $"{head}-{tail}";
    }

    // Switch expression: single arm vs many arms.
    public string Describe(
        int n)
    {
        return n switch
        {
            _ => "any",
        };
    }

    public string DescribeMany(
        object value)
    {
        return value switch
        {
            int i when i > 0 => "positive",
            int => "int",
            string
            {
                Length: 0,
            } => "empty",
            string
            {
                Length: > 0,
            } s => s,
            (
                int x,
                int y) => "pair",
            null => "null",
            _ => "other",
        };
    }

    public void Dispose()
    {
        Changed
            = null;

        _internal
            = null;
    }

    // try / catch (0, 1, 2+ catch clauses) / finally.
    public void Exceptions()
    {
        try
        {
            OneArg(
                1);
        }
        finally
        {
            _count
                = 0;
        }

        try
        {
            OneArg(
                2);
        }
        catch (InvalidOperationException)
        {
            _count
                = 1;
        }

        try
        {
            OneArg(
                3);
        }
        catch (InvalidOperationException ex)
        when (ex
            .Message
            .Length
            > 0)
        {
            _count
                = 2;
        }
        catch (Exception)
        {
            _count
                = 3;
        }
    }

    public async Task<int> FetchAsync(
        CancellationToken cancellationToken)
    {
        await Task.Delay(
            1,
            cancellationToken);

        return _count;
    }

    public static explicit operator FullSample(
        int value)
        => new FullSample(
            value);

    // Type argument lists: <T> vs <T, U>.
    public void Generics()
    {
        List<int> listOfOne
            = new();

        Dictionary<int, string> dictOfTwo
            = new();
    }

    public string Greet(
        string name)
    {
        return $"hello, {name}!";
    }

    // An invertible if — nested, single guarded body.
    public void Guarded(
        bool enabled)
    {
        if (!enabled)
        {
            return;
        }

        OneArg(
            1);

        ManyArgs(
            1,
            2,
            3);
    }

    // Object / collection / array / with initializers: 1 vs 2+.
    public void Initializers()
    {
        Coordinate oneField
            = new(
                1,
                2,
                3);

        List<int> manyItems
            = new()
            {
                1,
                2,
                3,
            };

        List<int> oneItem
            = new()
            {
                9,
            };

        var arrayMany
            = new[]
            {
                1,
                2,
                3,
            };

        var arrayOne
            = new[]
            {
                7,
            };

        Coordinate record
            = new(
                1,
                1,
                1);

        var withOne
            = record with
            {
                X = 5,
            };

        var withTwo
            = record with
            {
                X = 5,
                Y = 6,
            };
    }

    public bool IsBlank(
        string? text)
    {
        return text is null;
    }

    public bool IsNamed(
        string? name)
    {
        return name is not null;
    }

    // Lambda cardinality: () => , x => , (x, y) => ; single-call vs chained body.
    public void Lambdas()
    {
        Noop zero
            = () => OneArg(
                0);

        Func<int, int> one
            = x => x + 1;

        Func<int, int, int> two
            = (
                x,
                y) => x + y;

        Func<int, int> chained
            = x => new[]
            {
                x,
            }
                .Where(
                    v => v > 0)
                .Select(
                    v => v + 1)
                .Count();
    }

    // Multi-variable local declarations.
    public void Locals()
    {
        var a
            = 1;

        var b
            = 2;

        var c
            = 3;

        var single
            = 9;

        var explicitType
            = "x";
    }

    // All loops.
    public void Loops()
    {
        for (
            int i = 0;
            i < 3;
            i++)
        {
            OneArg(
                i);
        }

        var sequence
            = new[]
            {
                1,
                2,
            };

        foreach (var item in sequence)
        {
            OneArg(
                item);
        }

        var w
            = 0;

        while (w < 3)
        {
            w++;
        }

        do
        {
            w--;
        }
        while (w > 0);
    }

    public int ManyArgs(
        int x,
        int y,
        int z)
    {
        return x
            + y
            + z;
    }

    public int Mirror()
    {
        return Z;
    }

    // using statement, lock, checked, goto/labeled, local function.
    public int Misc()
    {
        using (FullSample disposable = new())
        {
            OneArg(
                disposable);
        }

        lock (this)
        {
            _count++;
        }

        checked
        {
            _count
                += 1;
        }

        var total
            = 0;

    start:

        total++;

        if (total < 2)
        {
            goto start;
        }

        int Helper(
            int seed)
        {
            return seed * 2;
        }

        return Helper(
            total);
    }

    // Parameter lists: 0, 1, 2+.
    public void NoArgs() { }

    public int OneArg(
        int x)
    {
        return x;
    }

    // Patterns: typed, relational, list, recursive.
    public bool Patterns(
        object value)
    {
        if (value is int and > 0)
        {
            return true;
        }

        if (value is string
            {
                Length: > 3,
            })
        {
            return true;
        }

        if (value is int[]
            {
                Length: 2,
            })
        {
            return true;
        }

        if (value is int[]
            [
                1,
                2,
                ..
            ])
        {
            return true;
        }

        return value is not null;
    }

    // LINQ query syntax.
    public IEnumerable<int> Positives(
        IEnumerable<int> source)
    {
        return source
            .Where(
                item => item > 0)
            .Select(
                item => item * 2);
    }

    public int Redundant(
        int value)
    {
        return value;
    }

    // Explicit-interface implementation.
    void IGreeter.Reset()
    {
        _count
            = 0;
    }

    // Switch with a single non-default case.
    public int Solo(
        int n)
    {
        return n switch
        {
            _ => n,
        };
    }

    // Interpolation and raw string.
    public string Strings(
        int n)
    {
        var interpolated
            = $"count is {n} and doubled {n * 2}";

        var raw
            = """a raw string""";

        return $"{interpolated}{raw}";
    }

    // Ternary.
    public int Ternary(
        int n)
        => n > 0
        ? n
        : -n;

    // Tuples: 2-element vs 3-element, plus deconstruction.
    public void Tuples()
    {
        var pair
            = (
                1,
                2);

        var triple
            = (
                1,
                2,
                3);

        var (
            left,
            right)
            = pair;

        var (
            a,
            b,
            c)
            = triple;
    }

    // throw statement.
    public void Validate(
        int n)
    {
        if (!(n < 0))
        {
            return;
        }

        throw new ArgumentException(
            "negative",
            nameof(n));
    }

    // Non-public Task method missing the Async suffix.
    private Task Load()
    {
        return Task.CompletedTask;
    }

    public static implicit operator int(
        FullSample sample)
        => sample._count;
}

public class NestedHost
{
    public int Use()
    {
        return new Inner().Value;
    }

    public class Inner
    {
        public int Value;
    }
}
