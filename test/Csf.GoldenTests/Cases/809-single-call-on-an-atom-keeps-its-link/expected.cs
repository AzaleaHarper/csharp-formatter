public class Orders
    : Base
{
    public async Task Calls(
        Order order,
        string text,
        CancellationToken token)
    {
        _orders.Add(order);

        _orders.AddRange(
            first,
            second);

        await _repository.SaveAsync(
            order,
            token);

        this.Save(
            order,
            token);

        base.Initialize(order);

        _shards[0].Flush(token);

        _handler?.Invoke(
            this,
            EventArgs.Empty);

        _log?.Write(text);

        "prefix".Equals(text);

        var total
            = _calculator.Sum(
                order.Subtotal,
                order.Tax);

        _orders.Add(
            Make(
                order.Id,
                2));
    }

    public void Chains(
        Order order,
        string text)
    {
        order
            .Items
            .Add(order);

        Make(1)
            .Add(order);

        Make()
            .Add(order);

        new StringBuilder()
            .Append(text);

        Console.Out
            .WriteLine(text);

        _orders
            .Where(o => o.Ok)
            .Select(o => o.Id);

        Make(
            order.Id,
            2)
            .Add(order);
    }

    public void Escapes()
    {
        var mark
            = typeof(SomeRatherLongTypeName)
                .GetCustomAttribute<SomeVeryLongAttribute>()
                ?.Value;

        var shortMark
            = typeof(Order).GetCustomAttribute<Mark>()?.Value;

        _orders.Record(
            order,
            $"The value is '{order}' and more text to carry it past eighty");

        _authenticationRepository
            .SaveTrustedDeviceRegistrationForTheUserNowPlease(
                order,
                text);

        _handlerWithALongName
            ?.InvokeTheRegisteredCallbackForThisEventRightNowPlease(
                order,
                text);

        _orders // why

            .Add(order);

        _items.Add(
            "a string literal long enough to carry this call line past eighty");

        _items.Add(
            x /* why */);
    }
}
