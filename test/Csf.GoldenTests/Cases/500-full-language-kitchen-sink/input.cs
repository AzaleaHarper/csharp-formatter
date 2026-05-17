// Full-language kitchen sink — exercises every C# construct group and every
// cardinality (0 / 1 / 2+) the formatter must handle. Deliberately unformatted.
#nullable enable
using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using static System.Math;
using Text = System.Text;

namespace Csf.Sample.Kitchen
{
    using System.Globalization;

    #region Types

    [Flags]
    public enum Mode { None = 0, Read = 1, Write = 2 }

    // Two-member enum (smallest the formatter round-trips; a one-member enum
    // currently fails the round-trip check — see Task 24).
    public enum Pair { Low, High }

    [Serializable]
    [Obsolete]
    public delegate int Transformer(int input);

    public delegate void Noop();

    public delegate TResult Combine<T, TResult>(T first, T second);

    public interface IGreeter
    {
        string Greet(string name);
        void Reset();
    }

    public interface IMarker { }

    public readonly struct PointStruct
    {
        public int X;
        public int Y;
        public PointStruct(int x, int y) { X = x; Y = y; }
        public int Sum() => X + Y;
    }

    public record Tiny(int A);

    public record Coordinate(int X, int Y, int Z)
    {
        public int Magnitude => X + Y + Z;
    }

    #endregion

    [Obsolete]
    public sealed class FullSample : IGreeter, IMarker, IDisposable
    {
        public int Z { get; set; }
        public int A { get; set; }
        static readonly int Tau = 6;
        const int Pi = 3;
        private int _count;
        private int _first, _second, _third;
        private bool Ready;
        public event EventHandler? Changed;
        private event EventHandler? _internal;

        public int Scaled
        {
            [Obsolete]
            get { return _count * 2; }
            private set { _count = value; }
        }

        public int Doubled => _count + _count;

        public int this[int index] => index + _count;

        public int this[int row, int col] { get { return row + col; } }

        public FullSample() { _count = 0; }

        public FullSample(int count) : this() { _count = count; }

        public FullSample(int count, int seed) : this(count) { _count = count + seed; }

        ~FullSample() { _count = 0; }

        public static FullSample operator +(FullSample left, FullSample right)
            => new FullSample(left._count + right._count);

        public static implicit operator int(FullSample sample) => sample._count;

        public static explicit operator FullSample(int value) => new FullSample(value);

        // Explicit-interface implementation.
        void IGreeter.Reset() { _count = 0; }

        public string Greet(string name) { return "hello, "+name+"!"; }

        // todo: review this banner constant
        public const string Banner = "this is a deliberately long banner string literal that comfortably exceeds the eighty column budget";

        // Parameter lists: 0, 1, 2+.
        public void NoArgs() { }

        public int OneArg(int x) { return x; }

        public int ManyArgs(int x, int y, int z) { return x+y+z; }

        // Non-public Task method missing the Async suffix.
        private Task Load() { return Task.CompletedTask; }

        public async Task<int> FetchAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(1, cancellationToken);
            return _count;
        }

        public int Mirror() { return this.Z; }

        public bool IsNamed(string? name) { return name != null; }

        public bool IsBlank(string? text) { return text == null; }

        public int Redundant(int value) { return (value); }

        public string Concatenate(string head, string tail) { return head + "-" + tail; }

        // An invertible if — nested, single guarded body.
        public void Guarded(bool enabled)
        {
            if (enabled)
            {
                OneArg(1);
                ManyArgs(1, 2, 3);
            }
        }

        // A switch statement convertible to a switch expression.
        public int Classify(int n)
        {
            switch (n)
            {
                case 0: return 100;
                case 1: return 200;
                default: return 0;
            }
        }

        // Switch with a single non-default case.
        public int Solo(int n)
        {
            switch (n)
            {
                default: return n;
            }
        }

        // LINQ query syntax.
        public IEnumerable<int> Positives(IEnumerable<int> source)
        {
            return from item in source where item > 0 select item * 2;
        }

        // Lambda cardinality: () => , x => , (x, y) => ; single-call vs chained body.
        public void Lambdas()
        {
            Noop zero = () => OneArg(0);
            Func<int, int> one = x => x + 1;
            Func<int, int, int> two = (x, y) => x + y;
            Func<int, int> chained = x => new[] { x }.Where(v => v > 0).Select(v => v + 1).Count();
        }

        // Invocation/argument cardinality: 0, 1, 2+ positional / named / mixed.
        public void Calls()
        {
            NoArgs();
            OneArg(1);
            ManyArgs(1, 2, 3);
            ManyArgs(x: 1, y: 2, z: 3);
            ManyArgs(1, z: 3, y: 2);
        }

        // Member-access chains: single vs fluent.
        public string Chains()
        {
            var single = new Text.StringBuilder().ToString();
            var fluent = new Text.StringBuilder().Append("a").Append("b").Append("c").ToString();
            return single + fluent;
        }

        // Type argument lists: <T> vs <T, U>.
        public void Generics()
        {
            var listOfOne = new List<int>();
            var dictOfTwo = new Dictionary<int, string>();
        }

        // Object / collection / array / with initializers: 1 vs 2+.
        public void Initializers()
        {
            var oneField = new Coordinate(1, 2, 3) { };
            var manyItems = new List<int> { 1, 2, 3 };
            var oneItem = new List<int> { 9 };
            int[] arrayMany = new[] { 1, 2, 3 };
            int[] arrayOne = new[] { 7 };
            var record = new Coordinate(1, 1, 1);
            var withOne = record with { X = 5 };
            var withTwo = record with { X = 5, Y = 6 };
        }

        // Tuples: 2-element vs 3-element, plus deconstruction.
        public void Tuples()
        {
            (int, int) pair = (1, 2);
            (int, int, int) triple = (1, 2, 3);
            var (left, right) = pair;
            var (a, b, c) = triple;
        }

        // Switch expression: single arm vs many arms.
        public string Describe(int n)
        {
            return n switch { _ => "any" };
        }

        public string DescribeMany(object value)
        {
            return value switch
            {
                int i when i > 0 => "positive",
                int => "int",
                string { Length: 0 } => "empty",
                string { Length: > 0 } s => s,
                (int x, int y) => "pair",
                null => "null",
                _ => "other",
            };
        }

        // Patterns: typed, relational, list, recursive.
        public bool Patterns(object value)
        {
            if (value is int and > 0) { return true; }
            if (value is string { Length: > 3 }) { return true; }
            if (value is int[] { Length: 2 }) { return true; }
            if (value is int[] [1, 2, ..]) { return true; }
            return value is not null;
        }

        // Interpolation and raw string.
        public string Strings(int n)
        {
            var interpolated = $"count is {n} and doubled {n * 2}";
            var raw = """a raw string""";
            return interpolated + raw;
        }

        // Ternary.
        public int Ternary(int n) => n > 0 ? n : -n;

        // All loops.
        public void Loops()
        {
            for (int i = 0; i < 3; i++) { OneArg(i); }
            int[] sequence = new[] { 1, 2 };
            foreach (var item in sequence) { OneArg(item); }
            int w = 0;
            while (w < 3) { w++; }
            do { w--; } while (w > 0);
        }

        // try / catch (0, 1, 2+ catch clauses) / finally.
        public void Exceptions()
        {
            try { OneArg(1); } finally { _count = 0; }
            try { OneArg(2); } catch (InvalidOperationException) { _count = 1; }
            try
            {
                OneArg(3);
            }
            catch (InvalidOperationException ex) when (ex.Message.Length > 0)
            {
                _count = 2;
            }
            catch (Exception)
            {
                _count = 3;
            }
        }

        // using statement, lock, checked, goto/labeled, local function.
        public int Misc()
        {
            using (var disposable = new FullSample())
            {
                OneArg(disposable);
            }
            lock (this)
            {
                _count++;
            }
            checked
            {
                _count = _count + 1;
            }
            int total = 0;
        start:
            total++;
            if (total < 2) { goto start; }
            int Helper(int seed) { return seed * 2; }
            return Helper(total);
        }

        // Multi-variable local declarations.
        public void Locals()
        {
            int a = 1, b = 2, c = 3;
            var single = 9;
            string explicitType = "x";
        }

        // throw statement.
        public void Validate(int n)
        {
            if (n < 0) { throw new ArgumentException("negative", nameof(n)); }
        }

        public void Dispose() { Changed = null; _internal = null; }
    }

    public class NestedHost
    {
        public class Inner
        {
            public int Value;
        }

        public int Use() { return new Inner().Value; }
    }
}
