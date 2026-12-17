using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Every line of formatted output indents by a whole multiple of 4, so indent guides line up:
/// wrap continuations (binary operators, chains, base lists) take a flat one-level (+4) indent
/// rather than a 2- or 3-space hang (spec § 2).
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
                    CSharpDocBuilder.BuildFromSource(
                        source));

        foreach (var line in rendered
            .Split(
                '\n'))
        {
            Assert.Equal(
                0,
                LeadingSpaces(
                    line)
                    % 4);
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
