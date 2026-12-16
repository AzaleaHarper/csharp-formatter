namespace Outer
{
    using System;

    namespace Inner.Deep
    {
        using System.Text;

        // The innermost type.
        public class A
        {
            public StringBuilder Builder { get; }
                = new();
        }
    }

    public class B
    {
        public DateTime Stamp { get; set; }
    }

    namespace Second
    {
        public enum Kind
        {
            One,
        }
    }
}
