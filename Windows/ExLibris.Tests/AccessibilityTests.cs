using ExLibris.Core.Text;

namespace ExLibris.Tests;

public sealed class AccessibilityTests
{
    [Theory]
    [InlineData(0, "0 seconds")]
    [InlineData(1, "1 second")]
    [InlineData(59.9, "59 seconds")]
    [InlineData(60, "1 minute")]
    [InlineData(723, "12 minutes 3 seconds")]
    [InlineData(3600, "1 hour")]
    [InlineData(61197, "16 hours 59 minutes 57 seconds")]
    [InlineData(double.NaN, "0 seconds")]
    public void Times_are_spoken_in_words(double seconds, string expected) =>
        Assert.Equal(expected, TextFormat.Spoken(seconds));
}
