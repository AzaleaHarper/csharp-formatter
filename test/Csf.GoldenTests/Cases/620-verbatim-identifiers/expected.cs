namespace Verbatim;

public delegate void @delegate(
    int @int);

public enum @enum
{
    @default = 1,
    @class,
}

public class @class
{
    private int @int;

    public @class(
        int @int)
    {
        this
            .@int
            = @int;
    }

    public int @class2 { get; set; }

    public int @string { get; set; }

    public event System.Action? @event;

    ~@class() { }

    public void @void(
        int @class,
        string @string = "x")
    {
        var @int
            = @class + 1;

        var tuple
            = (
                @class: @int,
                @string: @string);

        Use(
            @class: tuple
                .@class,
            @string: @string);

        var matched
            = this is
            {
                @string: 3
            };

        void @local() { }

        @local();
    }

    private void Use(
        int @class,
        string @string) { }
}
