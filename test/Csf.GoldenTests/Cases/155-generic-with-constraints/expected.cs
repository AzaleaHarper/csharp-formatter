public sealed class Result<TValue, TError>
    : IResult,
        IEquatable<Result<TValue, TError>>
    where TValue : notnull
    where TError : System.Exception
{
    public string M()
    {
        return "";
    }
}
