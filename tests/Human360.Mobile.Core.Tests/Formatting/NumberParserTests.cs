using Human360.Mobile.Core.Formatting;

namespace Human360.Mobile.Core.Tests.Formatting;

public sealed class NumberParserTests
{
    [Theory]
    [InlineData("36,8", 36.8)]
    [InlineData("36.8", 36.8)]
    [InlineData(" 37,5 ", 37.5)]
    [InlineData("118", 118)]
    [InlineData("36,80", 36.8)] // trailing zeros beyond the decimals are fine
    public void Accepts_comma_and_dot_decimal_separators(string text, double expected)
    {
        var result = NumberParser.Parse(text, 1);

        Assert.True(result.IsValid);
        Assert.Equal((decimal)expected, result.Value);
    }

    [Fact]
    public void Empty_text_is_reported_as_empty()
    {
        Assert.Equal(NumberProblem.Empty, NumberParser.Parse("   ", 0).Problem);
        Assert.Equal(NumberProblem.Empty, NumberParser.Parse(null, 0).Problem);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1,2,3")]
    [InlineData("1 18")] // inner whitespace is not a number separator
    public void Non_numbers_are_rejected(string text)
    {
        Assert.Equal(NumberProblem.NotNumber, NumberParser.Parse(text, 1).Problem);
    }

    [Fact]
    public void Whole_number_fields_reject_non_zero_decimals_but_accept_zero_fraction()
    {
        Assert.Equal(NumberProblem.NotInteger, NumberParser.Parse("118,5", 0).Problem);
        Assert.True(NumberParser.Parse("118,0", 0).IsValid);
    }

    [Fact]
    public void Too_many_decimals_are_rejected()
    {
        Assert.Equal(NumberProblem.TooManyDecimals, NumberParser.Parse("36,85", 1).Problem);
        Assert.Equal(NumberProblem.TooManyDecimals, NumberParser.Parse("36,800001", 1).Problem);
    }

    [Fact]
    public void Absurdly_long_digit_strings_do_not_throw()
    {
        var result = NumberParser.Parse(new string('9', 40), 0);

        Assert.Equal(NumberProblem.NotNumber, result.Problem);
    }
}
