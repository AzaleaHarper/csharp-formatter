namespace Foo;

public interface IFirst { }

public interface ISecond { }

public interface IThird { }

internal readonly record struct Marker(
    // e.g. "Positive" for count > 0.
    string Condition,
    object Holder)
{
    public bool IsSet
        => Condition.Length > 0;
}

public class Widget
    : IFirst, // the first contract
    // the second, kept apart
    ISecond,
    IThird // the last contract
{
    public int this[
        // the zero-based row
        int row]
        => row;

    public void Configure( // the options come first
        int depth, // in pixels
        // the height follows the depth
        int height,
        /* legacy: */ int legacy,
        [System.Obsolete] // kept for old callers
        int obsolete,
        int width // the last one
        )
    {
        Configure(
            depth,
            height,
            legacy,
            obsolete,
            width
            // nothing after the last argument
            );
    }

    public void Ignore<T>()
        where T : class // nothing to do
    {
    }

    public T Pick<T, U>(
        T first,
        U second)
        where T : class // reference types only
        // U is free
        where U : struct
    {
        return first;
    }

    public void Reset() // nothing to reset yet
    {
    }

    public int Twice(
        int value)
        // doubled
        => value * 2;
}

public class Holder<T>
    : IFirst
    where T : class // reference types only
{
}

public delegate void Notify(
    // who changed
    object sender,
    int code); // the code of the change
