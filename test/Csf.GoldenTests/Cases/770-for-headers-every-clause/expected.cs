// A `for` header puts every clause on a line of its own (spec § 3). A declaration whose value
// is written whole (an atom or a pair) keeps it beside `=` (exception 5); any other value
// splits at `=` as a declaration's does. A clause of several declarators, initializers or
// incrementors puts the first on the clause's line and every later one on a line of its own
// at that same level; an empty clause is a bare `;` line and `)` hugs the last clause; a
// comment between the items keeps the clause's text.
public class Loops
{
    public void Run(
        List<int> list,
        int n,
        int[] grid)
    {
        for (
            var i = 0;
            i < n;
            i++)
        {
        }

        for (
            var i = list.Count;
            i > 0;
            i--)
        {
        }

        for (
            var i = n - 1;
            i >= 0;
            i--)
        {
        }

        for (
            var i = Guid.NewGuid();
            i < n;
            i++)
        {
        }

        for (
            var i
                = Compute(
                    n);
            i < n;
            i++)
        {
        }

        for (
            var i
                = list.Count
                - Compute(
                    n);
            i < n;
            i++)
        {
        }

        for (
            int i = 0,
            j = n;
            i < j;
            i++,
            j--)
        {
        }

        for (
            i = 0,
            j
                = Compute(
                    n);
            i < j;
            i++)
        {
        }

        for (
            i = 0;
            i < n;
            i
                += Step(
                    n))
        {
        }

        for (
            ;
            i < n;)
        {
        }

        for (
            var i = 0;
            i < n
                && j
                    < Compute(
                        n);
            i++)
        {
        }

        for (
            int i = 0, /* second */ j = n;
            i < j;
            i++)
        {
        }

        for (
            var i = 0;
            i < n;
            i++, /* back */ j--)
        {
        }
    }
}
