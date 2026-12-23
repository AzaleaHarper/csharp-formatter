namespace Goldens.Elements;

public class Order
{
    public int[] QuantitiesOfEveryOrder { get; init; }
        = [];

    public int Quantity { get; init; }
}

// Atom indexes stay glued to the receiver while the line fits in 80 columns;
// past it `[` ends the line and the index takes the next, as any index does.
public class Store
{
    private readonly int[] _quantitiesOfEveryOrderInTheStore
        = [];

    private readonly Order[] _ordersOfEveryCustomer
        = [];

    private readonly Order _store
        = new();

    // A link holding the brackets moves with them, before they break.
    public int Held(
        int orderIndexInTheStoreForTheVanAtDepot)
    {
        return _store
            .QuantitiesOfEveryOrder[orderIndexInTheStoreForTheVanAtDepot];
    }

    public int HeldPast(
        int orderIndexInTheStoreForTheVanAtTheDepotOnTime)
    {
        return _store
            .QuantitiesOfEveryOrder[
                orderIndexInTheStoreForTheVanAtTheDepotOnTime];
    }

    // A link after the brackets moves first, the brackets staying whole.
    public int Link(
        int orderIndexInTheStoreForTheVanAtTheDepot)
    {
        return _ordersOfEveryCustomer[orderIndexInTheStoreForTheVanAtTheDepot]
            .Quantity;
    }

    public int Return(
        int orderIndexInTheStoreForAVanAt)
    {
        return _quantitiesOfEveryOrderInTheStore[orderIndexInTheStoreForAVanAt];
    }

    public int ReturnPast(
        int orderIndexInTheStoreForAVansAt)
    {
        return _quantitiesOfEveryOrderInTheStore[
            orderIndexInTheStoreForAVansAt];
    }
}
