using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Invariant tests for the "indent-guide friendly" rule: every line of formatted C#
/// output has a leading-whitespace count that is a whole multiple of 4. Wrap
/// continuations (binary operators, fluent chains, base lists, etc.) used to emit
/// 2- or 3-space hangs; they now all land on a flat one-level (+4) indent.
/// </summary>
public class IndentMultipleOfFourTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("""
        public class C
        {
            public int M(int firstReallyLongOperand, int secondReallyLongOperand, int thirdReallyLongOperand)
            {
                return firstReallyLongOperand + secondReallyLongOperand + thirdReallyLongOperand;
            }
        }
        """)]
    [InlineData("""
        public class C
        {
            public void M()
            {
                var result = users.Where(item => item > 0).Select(item => item * 2).ToList();
            }
        }
        """)]
    [InlineData("""
        public class Foo : IDisposable, IEquatable<Foo>, IComparable<Foo>
        {
            public void M() { }
        }
        """)]
    [InlineData("""
        public class C
        {
            public int Magnitude => xCoordinateValue + yCoordinateValue + zCoordinateValue;
        }
        """)]
    public void Every_Line_Leading_Space_Count_Is_A_Multiple_Of_Four(
        string source)
    {
        var rendered
            = _renderer
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        foreach (var line in rendered
                .Split(
                    '\n'))
        {
            Assert
                .Equal(
                    0,
                    LeadingSpaces(line) % 4);
        }
    }

    private static int LeadingSpaces(
        string line)
    {
        var count
            = 0;

        while (count < line.Length
            && line[count] == ' ')
        {
            count++;
        }

        return count;
    }
}
