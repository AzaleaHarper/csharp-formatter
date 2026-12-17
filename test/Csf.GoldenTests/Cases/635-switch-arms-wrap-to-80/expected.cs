namespace N;

public enum Kind
{
    Short,
    StandardValidationKind,
}

public enum Reason
{
    Short,
    DeclinedForSomeReason,
}

public enum Result
{
    None,
    Declined,
    DeclinedWithAVeryLongResultNameThatOverflows,
    ShortResultValueThatIsLongEnoughToOverflowTheLine,
    Other,
}

public class C
{
    public string Describe(
        int value)
        => value switch
        {
            1 => "one",
            2 => throw new System.ArgumentOutOfRangeException(
                nameof(value),
                value,
                "out of range"),
            int n when n > 100 => n
                .ToString()
                + " is a value well past a hundred",
            _ => "many",
        };

    public Result Map(
        bool flag,
        Kind kind,
        Reason reason)
        => (
            kind,
            reason,
            flag) switch
        {
            (
                Kind.Short,
                Reason.Short,
                _) => Result.None,
            (
                Kind.StandardValidationKind,
                Reason.DeclinedForSomeReason,
                false) => Result.Declined,
            (
                Kind.StandardValidationKind,
                Reason.DeclinedForSomeReason,
                true) => Result.DeclinedWithAVeryLongResultNameThatOverflows,
            (
                Kind.Short,
                Reason.DeclinedForSomeReason,
                _) => Result.ShortResultValueThatIsLongEnoughToOverflowTheLine,
            (
                Kind.StandardValidationKind,
                Reason.DeclinedForSomeReason,
                _)
                    when flag
                        && kind == Kind.Short
                    => Result.Other,
            _ => Result.None, // a trailing note long enough to run this line well past eighty columns
        };

    public bool Matches(
        object value)
    {
        if (value is (
            Kind.StandardValidationKind,
            Reason.DeclinedForSomeReason,
            false))
        {
            return true;
        }

        return false;
    }
}
