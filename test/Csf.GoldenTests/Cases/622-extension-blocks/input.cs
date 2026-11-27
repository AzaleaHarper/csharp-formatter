using System;
using System.Collections.Generic;
using System.Linq;

namespace Foo;

public static class SequenceExtensions
{
    public static int Twice(this int value) => value * 2;

    extension(IEnumerable<int> sequence)
    {
        public int this[int index] => sequence.ElementAt(index);

        public int Total() => sequence.Sum();

        public bool IsEmpty => !sequence.Any();

        public int this[int row, int column] { get { return sequence.ElementAt(row + column); } }
    }

    /// <summary>Generic receiver.</summary>
    extension<TKey, TValue>(IDictionary<TKey, TValue> dictionary) where TKey : notnull where TValue : class
    {
        public TValue? Find(TKey key, TValue? fallback) { return dictionary.TryGetValue(key, out var value) ? value : fallback; }

        public static IDictionary<TKey, TValue> operator +(IDictionary<TKey, TValue> left, IDictionary<TKey, TValue> right) => left;
    }

    // static members need no receiver name
    extension(string)
    {
        public static string Greeting => "hi";
        public static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
    }

    extension([System.Diagnostics.CodeAnalysis.NotNull] ref int number)
    {
        void Bump() { number++; }
    }

    extension(Guid) { }
}
