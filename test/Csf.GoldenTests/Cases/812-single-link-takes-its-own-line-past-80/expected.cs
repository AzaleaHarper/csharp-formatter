// A single link, a member or an argument-free call (`o.Id`, `Defaults.Scheme`, `o.Reset()`),
// stays on its receiver's line while that line fits in 80 columns; one column past it the
// link takes a line of its own, as a chain's links do, on a type too (her rulings 2026-12-23:
// a member and a call on a type chop past 80; a registration's link moves, its <...> whole).
// A capitalised dotted name the model cannot resolve reads as a type's name and stays whole,
// so `Defaults` is declared here; a namespace-qualified type's name is one name, its member
// alone taking the line below.
namespace Goldens.Links;

public class Links
{
    public void Argument80(
        Options options)
    {
        Use(
            options.TimeoutAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,
            1);
    }

    public void Argument81(
        Options options)
    {
        Use(
            options
                .TimeoutAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA,
            1);
    }

    public void Conditional80(
        Order order)
    {
        var quantity
            = order?.QuantityAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(quantity);
    }

    public void Conditional81(
        Order order)
    {
        var quantity
            = order
                ?.QuantityAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(quantity);
    }

    public void ConditionalCall80(
        Order order)
    {
        var reset
            = order?.ResetAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();

        Use(reset);
    }

    public void ConditionalCall81(
        Order order)
    {
        var reset
            = order
                ?.ResetAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();

        Use(reset);
    }

    public void Member80()
    {
        var scheme
            = Defaults.SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(scheme);
    }

    public void Member81()
    {
        var scheme
            = Defaults
                .SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(scheme);
    }

    public void Nullary80(
        Provider provider)
    {
        var service
            = provider.GetServiceAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();

        Use(service);
    }

    public void Nullary81(
        Provider provider)
    {
        var service
            = provider
                .GetServiceAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA();

        Use(service);
    }

    public void OnAType80()
    {
        var cookies
            = CookieHelper.CreateCollectionAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA(
                request,
                options);

        Use(cookies);
    }

    public void OnAType81()
    {
        var cookies
            = CookieHelper
                .CreateCollectionAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA(
                    request,
                    options);

        Use(cookies);
    }

    public void Qualified80()
    {
        var scheme
            = Goldens.Links.Defaults.SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(scheme);
    }

    public void Qualified81()
    {
        var scheme
            = Goldens.Links.Defaults
                .SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;

        Use(scheme);
    }

    public void Registration80(
        Services services)
    {
        services.AddScoped<IStore, StoreAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA>();
    }

    public void Registration81(
        Services services)
    {
        services
            .AddScoped<IStore, StoreAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA>();
    }

    public int Return80(
        Order order)
    {
        return order.QuantityAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;
    }

    public int Return81(
        Order order)
    {
        return order
            .QuantityAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA;
    }
}

public static class Defaults
{
    public const string Scheme
        = "x";

    public const string SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
        = "x";

    public const string SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
        = "x";

    public const string SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
        = "x";

    public const string
        SchemeAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
            = "x";
}
