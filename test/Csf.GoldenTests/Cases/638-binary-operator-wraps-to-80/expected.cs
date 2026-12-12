namespace N;

public class Checks
{
    public bool Matches(
        Item item)
    {
        if (item
                .ValidationErrorCode
                == ValidationErrorCodes.CardNumberIsNotValidForThisAccount
            && item
                .IsActive)
        {
            return true;
        }

        Use(
            firstQuantityValueFromTheOrder
                * secondQuantityValueFromTheOrderAndItsMuchLongerName,
            1);

        Use(
            firstQuantityValueFromTheOrder
                * secondQuantityValueFromTheOrderAndIts,
            2);

        Assert
            .Single(
                failures,
                x =>
                    x.PropertyName == "CardNumber"
                    && x.ErrorCode == ErrorCodes.CardNumberRejectedAsExpired);

        var isMatch
            = someLongValueFromTheRequestBody is SomeVeryLongTypeNameThatGoesPastEighty;

        Print(
            $"total: {firstQuantityValueFromTheOrder * secondQuantityValueFromTheOrderAndItsMuchLongerName}");

        return item
            .ValidationErrorCode
            != ValidationErrorCodes.CardNumberIsNotValidForThisAccount;
    }
}
