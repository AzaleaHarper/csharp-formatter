// A namespace name the source broke after a dot joins its line, as a using
// directive's name does (spec 4.3): the break between its tokens is not kept,
// and the name stays whole however long. The block-scoped form here becomes
// file-scoped (spec 4.6) and joins too.
namespace
    Company.Product.Processing.Services.MessageHandling.Validation.
    Strategies.Currency
{
    public sealed class CurrencyStrategyBenchmark
    {
        public int Run() => 1;
    }
}
