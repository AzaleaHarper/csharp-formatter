namespace Sample;

// A generic list in a `where` clause's one type constraint fits or chops (spec 4.3), as
// one in a base list does; the clause's other constraints stay on its line. A clause that
// fits is unchanged; one with a comment inside, or with several type constraints, is kept
// as written.
public abstract class Repository<
    TCardEntity,
    TAssociationEntity,
    TSpendEntity,
    TEntity>
    where TCardEntity : ICardEntity<
        TAssociationEntity,
        TSpendEntity,
        TEntity,
        TCardEntity>
    where TEntity : class, IEntity<
        TAssociationEntity,
        TSpendEntity,
        TCardEntity>, new()
    where TSpendEntity : ISpend<int>
    where TAssociationEntity : IAssociation<TCardEntity /* owner */, TSpendEntity, TEntity, TCardEntity>
{
    public abstract void Store<TValue>(
        TValue value)
        where TValue : notnull, IComparable<TValue>, IEquatable<TValue>, IConvertible, ICloneable;
}
