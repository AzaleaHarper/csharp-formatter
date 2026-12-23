public class Loops
{
    public int Arms(
        object value)
        => value switch
        {
            (Kind.Short,
             Reason.Short) => Make(
                 1,
                 2),
            (Kind.StandardValidationKindWithALongName,
             Reason.DeclinedForSomeLongReason) => 3,
            Point(5,
                  6) p => 4,
            _ => 0,
        };

    public bool Far(
        object aVeryLongSubjectVariableNameForTheTest)
        => aVeryLongSubjectVariableNameForTheTest is (
            Kind.StandardValidationKind,
            Reason.DeclinedForSomeReason);

    public void Headers(
        int n)
    {
        for (var index = 0;
             index < n;
             index++)
        {
            Use(index);
        }

        for (var x
                 = identifierThatTakesTheHuggedClauseToColumnEightyOneExactlyX;
             x < n;
             x++)
        {
        }

        for (
            var x = 0;
            identifierThatTakesTheHuggedConditionToColumnEightyOneExactlyXYZABC;
            x++)
        {
        }

        for ( // why
            var i = 0;
            i < n;
            i++)
        {
        }

        for (var i = 0; /* bound */
             i < n;
             i++)
        {
        }

        for (var i = 0;
             i < n; // to n
             i++)
        {
        }

        using (var a = Open(),
               b = Open())
        {
        }
    }

    public bool Nested(
        object o)
        => o is ((1,
                  2),
                 3);
}
