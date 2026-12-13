namespace Sample;

// A field, property, event or parameter too long for its line puts its name on the next
// line, one level in, the type kept whole above it (her rulings, 2026-12-12, wrap to 80);
// an `=`, `=>` or accessor list follows the name as before. A type too long by itself
// breaks inside a `<...>` of two or more items, one item per line, and the name goes one
// level deeper than the items; a list of one item never breaks. Methods, local functions,
// delegates, operators and indexers never break before their `(` or `[`: only their
// parameter list wraps. A name whose line would still be too long stays where it is, and
// a declaration that fits is unchanged.
public delegate IReadOnlyCollection<AccountTransaction> TransactionFilterForAccounts(
    Account account);

public sealed class AccountService
    : IAccountService
{
    private static readonly IReadOnlyDictionary<string, int>
        SomeQuiteLongStaticLookupTableName
            = new Dictionary<string, int>();

    private readonly IMappingDefinition<CustomerStateDefinition>
        _customerStateMappingDefinition;

    private readonly IReadOnlyDictionary<
        CustomerStateDefinitionKey,
        CustomerStateDefinitionValue>
            _customerStates;

    private readonly Task<IReadOnlyDictionary<
        CustomerStateDefinitionKey,
        CustomerStateDefinitionValue>>
            _pending;

    private readonly IResourceQueryBuilderFactory<IAuthorizationPagedQueryBuilder>
        _queryBuilderFactory;

    private readonly int _short;

    private readonly SomeVeryLongServiceNameForTheAccounts
        _someVeryLongServiceNameForTheAccounts;

    public AccountService(
        IReadOnlyDictionary<
            CustomerStateDefinitionKey,
            CustomerStateDefinitionValue>
                customerStates,
        IReadOnlyDictionary<string, IReadOnlyCollection<AccountTransaction>>
            transactionsByAccount,
        int count = 0)
    {
        _short
            = count;
    }

    public IReadOnlyCollection<AccountTransaction> this[
        AccountIdentifier accountIdentifier,
        AccountKind kind]
        => Find(accountIdentifier);

    public int Count { get; }

    public IReadOnlyCollection<AccountTransaction>
        RecentTransactionsOfTheAccount
            => _recent;

    IReadOnlyCollection<AccountTransaction>
        IAccountService.TransactionsForTheAccount { get; }

    public IReadOnlyCollection<AccountTransaction>
        TransactionsForTheCurrentAccount { get; init; }

    public event EventHandler<SomeVeryLongEventArgumentsTypeName>
        SomethingElseHappenedToIt
    {
        add
        {
        }
        remove
        {
        }
    }

    public event EventHandler<SomeVeryLongEventArgumentsTypeName>
        SomethingHappenedToTheAccount;

    public static AccountTransactionCollection operator +(
        AccountTransactionCollection left,
        AccountTransaction right)
    {
        return left;
    }

    public IReadOnlyCollection<TTransaction> FilterTheTransactionsOfAccount<TTransaction>(
        Guid accountId)
        where TTransaction : AccountTransaction
    {
        IReadOnlyCollection<TTransaction> LocalFilterOverTheTransactionsOfAccount(
            Guid id,
            params TTransaction[] extra)
        {
            return null;
        }

        return LocalFilterOverTheTransactionsOfAccount(
            accountId);
    }

    public async Task GetOrchardHarvestPredictionCompositeAsync_By_UniqueId_NotFound() { }

    public async Task<IReadOnlyCollection<AccountTransaction>> GetTransactionsForAccountAsync(
        Guid accountId)
    {
        return await _repository
            .GetAsync(
                accountId);
    }

    public void Record(
        [FromServices]
        IReadOnlyDictionary<string, AccountTransaction>
            transactionsByIdentifier) { }
}
