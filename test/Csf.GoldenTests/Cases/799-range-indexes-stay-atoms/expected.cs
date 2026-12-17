// A range of atoms is an atom, so an element access indexed by one stays one text; an index
// with parts chops the bracket list as an argument list (spec § 3, exception 3).
namespace Ranges;

public class Slices
{
    public int Read(
        int[] s,
        int i)
    {
        var a
            = s[1..^1];

        var b
            = s[2..];

        var c
            = s[..];

        var d
            = s[^1];

        var e
            = s[
                i + 1];

        var f
            = s[
                Compute(
                    i)..];

        return s[
            ..Compute(
                i)]
            .Length;
    }

    private static int Compute(
        int x)
        => x;
}
