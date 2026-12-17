// A single member link on a receiver with parts is no atom, yet it leaves the receiver only
// when the receiver breaks (spec § 4): `Make(1).Id` puts `.Id` on a line of its own after
// the argument list, where `(a + b).Id` and `"text".Length` stay whole. An index stays
// glued to its receiver whatever happens (exception 3) and a type test follows its operand.
namespace Links;

public class Gate
{
    public int Id()
        => Make(
            1)
            .Id;

    public int Length()
        => Make(
            1)
            .Name
            .Length;

    public void Record(
        int a,
        int b,
        int c,
        Order v)
    {
        var made
            = Make(
                1)
                .Id;

        var maybe
            = Make(
                1)
                ?.Id;

        var first
            = Make(
                1)[0];

        var boxed
            = Weigh(
                2,
                1) as object;

        var paired
            = (a + b).Id;

        var summed
            = (a
                + b
                + c)
                .Id;

        var created
            = new Order(
                1)
                .Id;

        var length
            = "text".Length;

        var bare
            = Make().Id;

        Make(
            1)
            .Id
            = v.Id;

        Use(
            Make(
                1)
                .Id);
    }

    private static Order Make(
        int id)
        => new Order();

    private static int Weigh(
        int a,
        int b)
        => a + b;

    private static Order Make()
        => new Order();

    private static void Use(
        int id) { }
}
