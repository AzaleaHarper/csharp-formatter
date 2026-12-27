using System;
using System.Diagnostics;

[assembly: CLSCompliant(false), DebuggerDisplay("x", Target = typeof(int))]
[module: Obsolete, Conditional("A")] // both

namespace Library;

public class Shelf
{
    private int _rows;

    public int Rows
    {
        [DebuggerStepThrough, DebuggerHidden] get => _rows;
        [DebuggerStepThrough] [Obsolete, DebuggerHidden] set => _rows = value;
    }

    public int Count()
    {
        [Conditional("A"), Conditional("B")]
        void Log() { }

        Log();
        return _rows;
    }
}
