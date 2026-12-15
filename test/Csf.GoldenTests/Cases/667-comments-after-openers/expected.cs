using System;
using System.Threading.Tasks;

public class C
{
    public int P { get; set; }

    public C F(
        int x = 0)
        => this;

    public async Task M(
        int a,
        bool b,
        C c,
        object o,
        Task t)
    {
        var castType
            = (/* c */ int)o;

        var castAfterType
            = (int /* c */)o;

        var castNullable
            = (int? /* c */)o;

        var castOperand
            = (int)/* c */ o;

        var castInParens
            = (int?)/* c */ o;

        var parens
            = (/* c */ o);

        var check
            = checked(/* c */ a);

        var checkKeyword
            = checked/* c */ (a);

        var negative
            = -/* c */ a;

        var not
            = !/* c */ b;

        var whenTrue
            = b
                ? /* c */ a
                : 1;

        var whenFalse
            = b
                ? a
                : /* c */ 1;

        var member
            = c
                ./* c */ P;

        var conditional
            = c
                ?./* c */ P;

        var conditionalMark
            = c?/* c */ .P;

        var conditionalTail
            = c
                ?.F()
                ./* c */ P;

        var conditionalNested
            = c
                ?.F()
                ?./* c */ P;

        var chain
            = c
                .F()
                ./* c */ P;

        var chainTail
            = c
                .F()
                ./* c */ P
                .F();

        var awaited
            = await /* c */ t;

        var arms
            = a switch
            { /* c */
                1 => 2,
                _ => 3,
            };

        var noArms
            = a switch
            { /* c */
            };

        var array
            = new[]
            { /* c */
                1,
                2,
            };

        var emptyArray
            = new int[] { /* c */ };

        C created
            = new()
            { /* c */
                P = 1
            };

        var hole
            = $"{/* c */ a}";

        var holeFormatted
            = $"{/* c */ a:N2}";

        var tuple
            = ( /* c */
                a,
                o);

        int[] list =
        [ /* c */
            1
        ];

        int[] emptyList
            = [/* c */ ];

        var lineAfterCast
            = (int)// c
                o;

        var lineAfterMinus
            = -// c
                a;

        var lineAfterMark
            = b
                ? // c
                    a
                : 1;

        var lineAfterDot
            = c.// c
                P;

        if (/* c */ b)
        {
        }

        if (// c
            b)
        {
        }

        while (/* c */ b)
        {
            break;
        }

        do
        {
        }
        while (/* c */ b);

        try
        {
        }
        catch (Exception)
        when (/* c */ b)
        {
        }
    }
}
