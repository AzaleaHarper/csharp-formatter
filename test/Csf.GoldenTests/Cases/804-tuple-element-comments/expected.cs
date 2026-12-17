// A tuple's elements keep their comments as a call's arguments do (spec § 2): a block
// comment after an element stays before its comma, a `//` comment after it follows the
// comma, a block comment before an element stays its label, and after the last element's
// `//` the `)` takes a line of its own. A comment right after `(` stays on that line.
public class Pairs
{
    public (int, int) Make(
        int x,
        int y)
    {
        var first
            = (
                x /* one */,
                y);

        var second
            = (
                x /* one */, // note
                y);

        var third
            = (
                x,
                /* label */ y);

        var fourth
            = (
                x,
                y // last
                );

        var fifth
            = ( /* opener */
                x,
                y);

        (
            int a /* a */,
            int b)
            = (
                1,
                2);

        return (
            Name: x /* n */,
            Other: y);
    }
}
