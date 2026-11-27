using System;
using System.Collections.Generic;
using System.Linq;

namespace Foo;

public static class SequenceExtensions
{
    public static int Twice(
        this int value)
        => value * 2;

    extension(
        IEnumerable<int> sequence)
    {
        public int this[
            int index]
            => sequence
                .ElementAt(
                    index);

        public int this[
            int column,
            int row]
        {
            get
            {
                return sequence
                    .ElementAt(
                        row + column);
            }
        }

        public bool IsEmpty
            => !sequence
                .Any();

        public int Total()
            => sequence
                .Sum();
    }

    /// <summary>Generic receiver.</summary>
    extension<TKey, TValue>(
        IDictionary<TKey, TValue> dictionary)
        where TKey : notnull
        where TValue : class
    {
        public static IDictionary<TKey, TValue> operator +(
            IDictionary<TKey, TValue> left,
            IDictionary<TKey, TValue> right)
            => left;

        public TValue? Find(
            TValue? fallback,
            TKey key)
        {
            return dictionary
                .TryGetValue(
                    key,
                    out var value)
                ? value
                : fallback;
        }
    }

    // static members need no receiver name
    extension(
        string)
    {
        public static string Greeting
            => "hi";

        public static string Repeat(
            int count,
            string text)
            => string
                .Concat(
                    Enumerable
                        .Repeat(
                            text,
                            count));
    }

    extension(
        [System.Diagnostics.CodeAnalysis.NotNull] ref int number)
    {
        private void Bump()
        {
            number++;
        }
    }

    extension(
        Guid) { }
}
