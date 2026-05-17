using System;

internal class UncommonStatements
{
    public void Classify(
        int n)
    {
        switch (n)
        {
            case 0:
            {
                goto case 1;
            }
            case 1:
            {
                Console.WriteLine(
                    "low");

                break;
            }
            default:
            {
                Console.WriteLine(
                    "other");

                break;
            }
        }
    }

    public void RetryLoop()
    {
        var attempts
            = 0;
        Retry:
        attempts++;

        if (!(attempts < 3))
        {
            return;
        }
        goto Retry;
    }

    public int Sum(
        int a,
        int b)
    {
        checked
        {
            return
                a
              + b;
        }
    }

    public int Wrap(
        int a,
        int b)
    {
        unchecked
        {
            return
                a
              + b;
        }
    }
}
