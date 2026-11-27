using System;

Number number = 3;
Console.WriteLine(number.IsWhole);

union Number(int, string) { public bool IsWhole => this is int; }
