namespace N;

// A generic list of one item stays on its line however long: in a type's own type
// parameters, a base list or a constraint (her rulings, 2026-12-12: "Chop 2+ items only",
// "Hmm no one line"). A generic method call's list never chops, whatever its length
// ("Every generic call"). In a type, a list of two or more still chops, one item per line.
public sealed class RealCardCipherDelegateStrategyRegistration
    : SomeVeryLongGenericBaseClassNameForTheRegistrations<SomeVeryLongTypeArgumentName>
{
    public static void Register<TStrategy>(
        IServiceCollection services)
        where TStrategy : IStrategyWithAVeryLongInterfaceName<TStrategyParameter>
    {
        services
            .AddCipherDelegateStrategiesFromAssemblyOf<RealCardCipherDelegateStrategy>()
            .AddProcessorsFromAssemblyOf<BinProcessor>();

        var executor
            = context
                .RequestServices
                .GetRequiredService<IActionResultExecutor<AjaxRedirectToActionResult>>();

        var configured
            = ConfigureTheOptionsForTheRegistration<MvcDataAnnotationsLocalizationOptionsConfiguration>();

        services
            .AddSingleton<IRealCardStatePostProcessor, RealCardStatePostProcessorWithALongName>();
    }
}

public abstract class VirtualCardEntityExportAmazonSnsRequestFactoryBase<TVirtualCardEntity>
    : IDisposable { }

public abstract class TrackerEntityExportAmazonSnsRequestFactoryBase<
    TTrackerEntity,
    TEntityExport>
    : IDisposable { }
