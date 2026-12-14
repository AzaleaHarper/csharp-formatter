namespace N;

// A generic list of one item stays on its line however long: in a type's own type
// parameters, a base list or a constraint (her rulings, 2026-12-12: "Chop 2+ items only",
// "Hmm no one line"). A generic method call's list never chops, whatever its length
// ("Every generic call"). In a type, a list of two or more still chops, one item per line.
public sealed class HardBookLookupDelegateStrategyRegistration
    : SomeVeryLongGenericBaseClassNameForTheRegistrations<SomeVeryLongTypeArgumentName>
{
    public static void Register<TStrategy>(
        IServiceCollection services)
        where TStrategy : IStrategyWithAVeryLongInterfaceName<TStrategyParameter>
    {
        services
            .AddLookupDelegateStrategiesFromAssemblyOf<HardBookLookupDelegateStrategy>()
            .AddProcessorsFromAssemblyOf<TagProcessor>();

        var executor
            = context
                .RequestServices
                .GetRequiredService<IActionResultExecutor<JsonRedirectToActionResult>>();

        var configured
            = ConfigureTheOptionsForTheRegistration<MvcDataAnnotationsLocalizationOptionsConfiguration>();

        services
            .AddSingleton<IHardBookStatePostProcessor, HardBookStatePostProcessorWithALongName>();
    }
}

public abstract class PublicShelfRecordReportSimpleBusRequestFactoryBase<TPublicShelfRecord>
    : IDisposable { }

public abstract class LibraryRecordReportSimpleBusRequestFactoryBase<
    TLibraryRecord,
    TRecordReport>
    : IDisposable { }
