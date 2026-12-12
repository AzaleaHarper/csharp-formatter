namespace N;

public static class Registrations
{
    public static object Add(
        object lifetime,
        Services services)
    {
        return services
            .Add(
                _ =>
                    Factory
                        .Create(
                            encryptionContextByType,
                            encryptionContextById),
                lifetime);
    }

    public static void Use(
        Services services)
    {
        services
            .Configure(
                options =>
                    options.SomeLongPropertyName == SomeOtherType.DefaultValue,
                1);

        System.Func<int, int> transform
            = value => ComputeSomethingLong(value, value + 1, value + 2);

        services
            .Configure(
                x => x.Short,
                3);

        services
            .Configure(
                first =>
                    second =>
                        Combine(
                            first,
                            second,
                            "a value long enough to wrap"),
                4);
    }
}
