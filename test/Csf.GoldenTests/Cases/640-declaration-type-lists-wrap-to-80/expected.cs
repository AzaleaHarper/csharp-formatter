namespace N;

public abstract class TrackerRecoveryEntityExportWorkerBase<
    TTrackerRecoveryEntityExportWorker,
    TEntityExport>
    : ExportWorkerBase<
        ExportConsumerContext<TTrackerEntity, TEntityExport, TEntity>,
        TEntityExport,
        TEntity,
        TExtra>,
    IDisposable
{
    public void Run() { }
}

public sealed partial class TrackerEntityExportConsumerWorker<
    TTrackerEntity,
    TEntityExport,
    TEntity>(
    ILogger logger)
    : ConsumerWorker<TTrackerEntity, TEntityExport>(
        logger)
{
    public void Run()
    {
        services
            .AddSingleton<
                ITrackerEntityExportConsumerServiceLogger<
                    TrackerEntity,
                    TrackerEntityExport,
                    Entity>>();

        var options
            = Arg.Any<
                Action<
                    IMappingOperationOptions<
                        object,
                        List<VirtualCardMerchantCurrency>>>>();

        var shortOne
            = Substitute.For<IShort>();
    }
}

public class Short<TKey, TValue>
    : Base<TKey, TValue> { }

public interface IEntityExportConsumerServiceLogger<
    TExportEntity,
    TEntityExport,
    TEntity> { }

public record Positional<
    TFirstLongTypeParameterName,
    TSecondLongTypeParameterName>(
    int X);

public class WithConstraint<
    TFirstLongTypeParameterName,
    TSecondLongTypeParameterName>
    where TFirstLongTypeParameterName : class { }

public class Commented</* key */ TKey, TValueWithAVeryLongNameThatRunsPastTheEndOfTheLine> { }
