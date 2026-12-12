namespace Foo;

// A line starting with `#` inside a raw string is not a directive, and a run of blank
// lines inside a literal is its content: the renderer's text passes leave a literal's own
// lines alone.
public class Templates
{
    public const string Readme
        = """
        # Title

        Some text.


        ## Section
        More text.
        """;

    public const string Spaced
        = @"first


second";
#pragma warning disable CS0618
    public const string Shell
        = """
        #!/bin/sh

        # a comment
        echo hi
        """;
}
