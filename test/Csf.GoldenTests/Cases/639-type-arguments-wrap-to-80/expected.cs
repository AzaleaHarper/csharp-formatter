namespace N;

// A generic method call's type argument list stays on its line however long, in a chain
// link, after `this.` and on its own (her ruling, 2026-12-12: "Every generic call"); its
// argument list still chops. An omitted list and a short one are unchanged.
public static class Registrations
{
    public static void Add(
        IServiceCollection services)
    {
        services
            .AddScoped<IAccessGroupAssociationService, AccessGroupAssociationService>()
            .AddScoped<IShort, Short>();

        services
            .AddScoped<IAccessGroupAssociationService, AccessGroupAssociationServiceImpl>();

        var map
            = Create<Dictionary<string, int>, SomeLongResultTypeName, AnotherLongTypeName>(
                value);

        var cache
            = this
                .Resolve<IAccessGroupAssociationRepository, AccessGroupAssociationRow>();

        services
            .AddOptions<SomeLongOptionsTypeName, AnotherOptionsTypeName>(
                options => options
                    .Enabled = true);

        var open
            = typeof(Dictionary<,>);

        var x
            = Method<int, string>(
                1);
    }
}
