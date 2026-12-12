using System;

namespace Foo;

// Comments and directives inside an accessor list keep their places.
public class Settings
{
    private int _count;

    private string _name
        = "";

    public int Count
    {
        // read often
        get
            => _count; // cached
        // validated by the caller
        set
            => _count = value;
        // no init accessor
    }

    public int Debug
    {
        get
            => _count;
#if DEBUG
        set
            => _count = value;
#endif
    }

    public string Name
    {
        get
            => _name;
#pragma warning disable CS0618 // the setter is obsolete
        [Obsolete]
        set
        {
            _name
                = value;
        } // end of setter
#pragma warning restore CS0618
    }

    public int Plain
    {
        get;
        // set only here
        set;
    }

    public int Same
    { // both accessors
        get;
        set; // auto
    }
}

// A comment closing a block or an empty body sits directly above its brace.
public class Bodies
{
    public void Configure()
    {
        Prepare();
        // nothing else to do
    }

    public void Prepare()
    {
        // nothing to prepare yet
    }
}
