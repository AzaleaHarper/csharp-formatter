// The parentheses around a lambda's single parameter go when they carry nothing (spec § 10,
// § 12): `(x) => x` becomes `x => x`. They stay around a typed parameter, a modifier, a
// default or an attribute, on a lambda with its own attributes or a return type, and where a
// comment sits inside them; a single parameter, typed or not, is one part and never chops.
using System;
using System.Threading.Tasks;

public class Lists
{
    public void Run()
    {
        var one
            = x => x;

        var discarded
            = _ => 1;

        var started
            = async x => await x;

        var kept
            = static x => x;

        var nested
            = x => y => x + y;

        var blocked
            = x =>
            {
                Use(
                    x);
            };

        var typed
            = (int x) => x;

        var byRef
            = (ref int x) => x;

        var defaulted
            = (int x = 1) => x;

        var attributed
            = ([Description("x")] int x) => x;

        var tagged
            = [Description("f")] (x) => x;

        var returning
            = int (x) => x;

        var twoDiscards
            = (
                _,
                _) => 1;

        var commented
            = (/* why */ x) => x;

        Register(
            x => x.Id);

        Register(
            (Order x) => x.Id);
    }

    private static void Use(
        object value) { }

    private static void Register(
        Func<Order, int> pick) { }
}
