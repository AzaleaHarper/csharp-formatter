using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public class Hugs
{
    public object Argument(
        RuleBuilder ruleBuilder,
        Func<object, object> allowedMethodsAccessor)
    {
        return ruleBuilder
            .MustAsync(
                (instance,
                 loginPolicy,
                 context,
                 cancellationToken) => AreMeetableAsync(
                     allowedMethodsAccessor(
                         instance),
                     context,
                     loginPolicy,
                     cancellationToken));
    }

    public void Comments(
        int x,
        int y)
    {
        Func<int, int, int> afterOpen
            = ( // why
                left,
                right) => left;

        Func<int, int, int> afterOpenBreaks
            = ( // why
                left,
                right) => Merge(
                    left,
                    right);

        Func<int, int, int> aboveFirst
            = (
                // first
                left,
                right) => left;

        Func<int, int, int> afterLast
            = (
                left,
                right // last
                ) => left;

        Func<int, int, int> between
            = (left, // the left
               right) => left;

        var tupleAfterLast
            = (
                x,
                y // last
                );

        var tupleBetween
            = (x, // the x
               y);
    }

    public void FarRight(
        Builder builder,
        Flow flow)
    {
        builder
            .AddTrustedDeviceServiceMock(
                authorizeTrustedDeviceAsyncFunc: () => (
                    TrustedDeviceMock.Identity,
                    AuthorizeFailedReason.None));

        var title
            = flow switch
            {
                Flow.Recovery => (Resources.WindowTitle_Flow_Recovery,
                                  Resources.WindowTitle_Step_Unconfirmed),
                _ => (Resources.WindowTitle_Default,
                      Resources.WindowTitle_Step_Default),
            };

        builder
            .Register(
                handlerForTheTrustedDeviceFlowWithAVeryLongName: (
                    trustedDeviceIdentity,
                    cancellationToken) => Handle(
                        trustedDeviceIdentity,
                        cancellationToken));
    }

    public void Positions(
        Dictionary<(int, int), int> grid,
        int x,
        int y)
    {
        Func<int, int, int> merge
            = (left,
               right) => Merge(
                   left,
                   right);

        Func<int, int, int> sum
            = (left,
               right) => left + right;

        Func<int, int, Task<int>> later
            = async (left,
                     right) => await Delay(
                         left,
                         right);

        Func<int, int, int> block
            = (left,
               right) =>
            {
                return Merge(
                    left,
                    right);
            };

        var pair
            = (first: x,
               second: Merge(
                   x,
                   y));

        var (a,
             b)
            = (x,
               y);

        (a,
         b)
            = (b,
               a);

        var cell
            = grid[(x,
                    y)];

        Run(
            (x,
             y) => (y,
                    x));

        Run(
            x => Merge(
                x,
                1));

        Run(
            delegate (
                int left,
                int right)
            {
                return left;
            });
    }

    public (int First, int Second) Returned(
        int x)
        => (x,
            x + 1);

    public (int, int) Statement(
        int x)
    {
        return (x,
                Merge(
                    x,
                    1));
    }
}
