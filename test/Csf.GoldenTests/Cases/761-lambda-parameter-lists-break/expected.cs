// A parenthesized lambda parameter list of one or more parameters chops as a method's does,
// whatever the width (spec § 10): `(` ends the line, one parameter per line one level in,
// `) =>` ending the last with the body after it. An empty `()` stays inline and a single
// parameter without parentheses is an atom. An anonymous method's list chops the same way.
public class Lists
{
    public Func<int, int, int> Add
        = (
            a,
            b) => a + b;

    public void Run(
        List<int> items)
    {
        Combine(
            (
                x,
                y) => x + y);

        var add
            = (
                int a,
                int b) => a + b;

        var one
            = (
                x) => x;

        var typed
            = (
                int x) => x;

        var none
            = () => 1;

        Register(
            x => x.Id);

        var total
            = items
                .Aggregate(
                    0,
                    (
                        acc,
                        x) => acc + x);

        var indexed
            = items
                .Select(
                    (
                        x,
                        i) => x * i)
                .ToList();

        var secret
            = app
                .MapGet(
                    "/admin",
                    [Authorize] () => "secret");

        var track
            = async (
                string trackingNumber,
                CancellationToken cancellationToken) => await Track(
                trackingNumber,
                cancellationToken);

        var del
            = delegate (
                int x,
                int y)
            {
                return x + y;
            };

        var del0
            = delegate { };

        Func<int, int, int> pick
            = (
                firstOperandWithALongName,
                secondOperandWithALongName) => firstOperandWithALongName;
    }
}
