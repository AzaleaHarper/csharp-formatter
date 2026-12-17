using System;

Number number
    = 3;

Console
    .WriteLine(
        number
            .IsWhole);

internal union Number(
    int,
    string)
{
    public bool IsWhole
        => this is int;
}
