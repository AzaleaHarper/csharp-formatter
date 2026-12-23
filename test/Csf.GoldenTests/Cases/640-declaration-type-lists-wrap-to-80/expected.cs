namespace N;

public abstract class LibraryArchivalRecordReportWorkerBase<
    TLibraryArchivalRecordReportWorker,
    TRecordReport>
    : ReportWorkerBase<
        ReportConsumerContext<TLibraryRecord, TRecordReport, TEntity>,
        TRecordReport,
        TEntity,
        TExtra>,
    IDisposable
{
    public void Run() { }
}

public sealed partial class LibraryRecordReportConsumerWorker<
    TLibraryRecord,
    TRecordReport,
    TEntity>(
    ILogger logger)
    : ConsumerWorker<TLibraryRecord, TRecordReport>(logger)
{
    public void Run()
    {
        services
            .AddSingleton<ILibraryRecordReportConsumerServiceLogger<LibraryRecord, LibraryRecordReport, Entity>>();

        var options
            = Arg
                .Any<Action<IMappingOperationOptions<object, List<PublicShelfSupplierCurrency>>>>();

        var shortOne
            = Substitute.For<IShort>();
    }
}

public class Short<TKey, TValue>
    : Base<TKey, TValue> { }

public interface IRecordReportConsumerServiceLogger<
    TReportRecord,
    TRecordReport,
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
