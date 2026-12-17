// A lambda parameter may carry a modifier (ref, in, out, ref readonly) with no
// type when the delegate supplies it; the list lays out as a typed one does.
using System;

namespace Parsing;

public delegate bool TryParser(
    string text,
    out int value);

public delegate void Mutator(
    ref int value);

public delegate int Reader(
    in int value);

public delegate void Printer(
    ref readonly int value);

public static class Lambdas
{
    public static void Register(
        Action<Mutator> mutators,
        Action<TryParser> parsers,
        Action<Printer> printers,
        Action<Reader> readers)
    {
        TryParser parse
            = (
                text,
                out value) => int.TryParse(
                text,
                out value);

        Mutator doubleIt
            = (
                ref value) => value *= 2;

        Reader read
            = (
                in value) => value + 1;

        Mutator clamp
            = (
                ref value) =>
            {
                if (value < 0)
                {
                    value
                        = 0;
                }

                if (value > 100)
                {
                    value
                        = 100;
                }
            };

        Printer print
            = (
                ref readonly value) => Console.WriteLine(
                value);

        parsers(
            parse);

        mutators(
            doubleIt);

        readers(
            read);

        mutators(
            clamp);

        printers(
            print);

        parsers(
            (
                text,
                out value) => int.TryParse(
                text
                    .Trim()
                    .Replace(
                        "_",
                        string.Empty,
                        StringComparison.Ordinal),
                out value)
                && value >= 0);

        mutators(
            (
                ref value) => value++);

        readers(
            (
                in value) => value);
    }
}
