// C# 11 checked operators: `operator checked +` and `explicit operator checked int` keep
// their `checked`, and an explicit interface implementation keeps its `IAdd<S>.`.
readonly struct Money : IAdd<Money>
{
    public long Cents { get; }
    public Money(long cents) => Cents = cents;
    public static Money operator +(Money left, Money right) => new Money(left.Cents + right.Cents);
    public static Money operator checked +(Money left,Money right) => new Money(checked(left.Cents + right.Cents));
    public static Money operator -(Money value) => new Money(0 - value.Cents);
    public static Money operator checked -(Money value) => new Money(checked(0 - value.Cents));
    public static explicit operator int(Money m) => (int)m.Cents;
    public static explicit operator checked int(Money m) => checked((int)m.Cents);
    static Money IAdd<Money>.operator checked *(Money left, Money right) { return new Money(checked(left.Cents * right.Cents)); }
    static Money IAdd<Money>.operator *(Money left, Money right) { return new Money(left.Cents * right.Cents); }
}

interface IAdd<TSelf> where TSelf : IAdd<TSelf>
{
    static abstract TSelf operator +(TSelf left, TSelf right);
    static abstract TSelf operator checked +(TSelf left, TSelf right);
    static abstract TSelf operator *(TSelf left, TSelf right);
    static abstract TSelf operator checked *(TSelf left, TSelf right);
    static abstract explicit operator int(TSelf value);
    static abstract explicit operator checked int(TSelf value);
}
