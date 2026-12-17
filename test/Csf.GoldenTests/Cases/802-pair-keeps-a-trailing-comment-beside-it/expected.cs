// A pair (spec § 3) stays whole when a comment follows its last operand: that comment
// trails the whole expression, and the statement or argument that ends there places it,
// so it does not break the pair. A comment between the operands still breaks it.
public class PairTrailingComment
{
    public bool Check(
        int x,
        int y)
    {
        var positive
            = x > 0 /* above zero */;

        var marked
            = x > 0 // above zero
                ;

        if (x > 0 /* above zero */)
        {
            return positive;
        }

        var both
            = x > 0
            && y > 0 /* both above zero */;

        var split
            = x /* the count */
            > 0;

        return x > 0 /* above zero */
            && marked
            && both
            && split;
    }
}
