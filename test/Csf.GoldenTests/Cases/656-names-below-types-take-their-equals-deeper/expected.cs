// A local too long for its type and name on one line puts the name below the type, as a
// field does, and what continues the name's line (`= value`, `=> body`) goes one level
// deeper than the name (her ruling 2026-12-13: "Locals with long names yes, that = should
// be indented to the right more for the name").
namespace Goldens.NamesBelowTypes;

public sealed class GreenhouseClimate
{
    public IReadOnlyDictionary<CustomerStateDefinitionKey, CustomerStateValue>
        CustomerStatesByKey { get; }
            = new Dictionary<CustomerStateDefinitionKey, CustomerStateValue>();

    public OrchardHarvestPredictionComposite
        ExpectedOrchardHarvestPredictionCompositeBlock
    {
        get
        {
            return _expectedOrchardHarvestPredictionComposite;
        }
    }

    public int Short { get; }
        = 2;

    public event EventHandler<OrchardHarvestPredictionCompositeEventArgs>
        OrchardHarvestPredictionCompositeChanged
            = delegate
            {
            };

    public void Measure(
        OrchardHarvestPredictionComposite
            expectedOrchardHarvestPredictionComposite = null,
        OrchardHarvestPredictionCompositeKind
            expectedOrchardHarvestPredictionKind
                = OrchardHarvestPredictionCompositeKind.Real)
    {
        OrchardHarvestPredictionComposite
            expectedOrchardHarvestPredictionComposite2
                = CreateAggregate(
                    1,
                    2);

        OrchardHarvestPredictionComposite
            expectedOrchardHarvestPredictionComposite3;

        using GreenhouseClimateBenchmarkRunner<GerminationBenchmarkContext>
            benchmarkRunner
                = Create();

        const OrchardHarvestPredictionCompositeKind
            expectedOrchardHarvestPredictionKind2
                = OrchardHarvestPredictionCompositeKind.Real;

        IReadOnlyDictionary<
            CustomerStateDefinitionKey,
            IReadOnlyList<CustomerStateValue>>
                statesByKey
                    = Create();

        IReadOnlyList<OrchardHarvestPredictionComposite>
            expectedOrchardHarvestPredictions =
            [
                one,
                two
            ];

        var someVeryLongLocalVariableNameThatGoesOnAndOnAndOnAndOnForeverAndEver
            = Create();

        var count
            = 3;
    }
}
