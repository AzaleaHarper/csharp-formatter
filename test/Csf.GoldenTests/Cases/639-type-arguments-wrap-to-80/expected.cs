namespace N;

public static class Registrations
{
    public static void Add(
        IServiceCollection services)
    {
        services
            .AddScoped<
                IAccessGroupAssociationService,
                AccessGroupAssociationService>()
            .AddScoped<IShort, Short>();

        services
            .AddScoped<
                IAccessGroupAssociationService,
                AccessGroupAssociationServiceImpl>();

        var map
            = Create<
                Dictionary<string, int>,
                SomeLongResultTypeName,
                AnotherLongTypeName>(
                value);

        var cache
            = this
                .Resolve<
                    IAccessGroupAssociationRepository,
                    AccessGroupAssociationRow>();

        services
            .AddOptions<SomeLongOptionsTypeName, AnotherOptionsTypeName>(
                options => options.Enabled = true);

        var open
            = typeof(Dictionary<,>);

        var x
            = Method<int, string>(
                1);
    }
}
