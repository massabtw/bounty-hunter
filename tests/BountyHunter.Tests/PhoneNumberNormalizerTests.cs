using BountyHunter.Application.Services;

namespace BountyHunter.Tests;

public sealed class PhoneNumberNormalizerTests
{
    [Theory]
    [InlineData("(41) 99999-8888", "+5541999998888", "https://wa.me/5541999998888")]
    [InlineData("41 3333-4444", "+554133334444", "https://wa.me/554133334444")]
    [InlineData("+55 41 99999-8888", "+5541999998888", "https://wa.me/5541999998888")]
    [InlineData("041 99999-8888", "+5541999998888", "https://wa.me/5541999998888")]
    public void NormalizeBrazil_FormatsCorrectly(string input, string expectedE164, string expectedUrl)
    {
        var result = PhoneNumberNormalizer.NormalizeBrazil(input);

        Assert.Equal(expectedE164, result.E164);
        Assert.Equal(expectedUrl, result.WhatsAppUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sem telefone")]
    public void NormalizeBrazil_ReturnsNullsForInvalidOrEmpty(string? input)
    {
        var result = PhoneNumberNormalizer.NormalizeBrazil(input);

        Assert.Null(result.E164);
        Assert.Null(result.DigitsOnly);
        Assert.Null(result.WhatsAppUrl);
    }
}
