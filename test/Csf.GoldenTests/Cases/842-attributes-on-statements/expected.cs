internal class Shelf
{
    private int Count(
        bool full,
        object gate)
    {
        [First,
            Second]
        {
            Reset();
        }

        [First]
        if (full)
        {
            return 1;
        }
        else
            [First]
            if (gate is null)
            {
                return 2;
            }

        [First]
        lock (gate)
        {
        }

        [First]
        for (;;)
        {
            [First]
            break;
        }

        [First]
        ;

        while (full)
            [First]
            {
                [First]
                continue;
            }
#if WIDE
        [First]
        Reset();
#endif
        [First]
        return 0;
    }
}
