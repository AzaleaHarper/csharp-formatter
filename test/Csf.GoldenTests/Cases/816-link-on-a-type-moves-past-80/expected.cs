namespace Goldens.TypeLinks;

public interface IStoreOfEveryOrderForTheVansAtTheDepotsOnTimeNow { }

public interface IStoresOfEveryOrderForTheVansAtTheDepotsOnTimeNow { }

public static class OrderFormatting
{
    public static string JoinEveryQuantityOfTheOrdersForTheVansAtDepot(
        int[] quantities,
        string separator)
        => "";

    public static string JoinEveryQuantityOfTheOrdersForTheVansAtTheDepotOnTime(
        int[] quantities,
        string separator)
        => "";
}

// The link on a type that starts a chain stays on the type's line while it
// fits: a link with no arguments while its line does, a call while
// `Type.Name(` does; past it, it takes a line of its own as the others do.
public class Fixtures
{
    public string Call(
        int[] quantities)
    {
        var text
            = OrderFormatting.JoinEveryQuantityOfTheOrdersForTheVansAtDepot(
                quantities,
                ", ")
                .Trim();

        return text;
    }

    public string CallPast(
        int[] quantities)
    {
        var text
            = OrderFormatting
                .JoinEveryQuantityOfTheOrdersForTheVansAtTheDepotOnTime(
                    quantities,
                    ", ")
                .Trim();

        return text;
    }

    public object Store()
    {
        var store
            = Substitute.For<IStoreOfEveryOrderForTheVansAtTheDepotsOnTimeNow>()
                .Received()
                .Count();

        return store;
    }

    public object StorePast()
    {
        var store
            = Substitute
                .For<IStoresOfEveryOrderForTheVansAtTheDepotsOnTimeNow>()
                .Received()
                .Count();

        return store;
    }
}
