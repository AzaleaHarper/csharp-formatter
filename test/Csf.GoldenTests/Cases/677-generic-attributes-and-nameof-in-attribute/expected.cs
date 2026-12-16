using System;
using System.Diagnostics.CodeAnalysis;

[AttributeUsage(
    AttributeTargets.All,
    AllowMultiple = true)]
internal class ValidatorAttribute<T>
    : Attribute
{
    public ValidatorAttribute(
        string member = "") { }

    public int Order { get; set; }
}

[Validator<int>]
[Validator<string>(
    nameof(Account.Balance),
    Order = 2)]
internal class Account
{
    public decimal Balance { get; set; }

    [Validator<Account>(nameof(Balance))]
    public string Owner { get; set; }
        = "";

    [return: NotNullIfNotNull(nameof(fallback))]
    public string? Describe(
        [Validator<decimal>] decimal amount,
        string? fallback)
        => amount > 0
            ? amount
                .ToString()
            : fallback;

    [Obsolete(nameof(Describe) + " is going away")]
    public void Legacy() { }
}
