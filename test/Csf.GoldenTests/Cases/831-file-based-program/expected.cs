#!/usr/bin/env dotnet
#:package Humanizer@2.14.1
#:property PublishAot=false
// counts the books
using System;
using System.Linq;

var books
    = args.Length > 0
    ? args
    : new[]
    {
        "one",
        "two",
    };
#if LOUD
Console.WriteLine($"{books.Length} BOOKS");
#else
Console.WriteLine($"{books.Length} books");
#endif
return books.Count(
    b => b.Length > 3);
