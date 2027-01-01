namespace BountyHunter.Application.Services;

public static class PhoneNumberNormalizer
{
    public sealed record NormalizedPhone(string? E164, string? DigitsOnly, string? WhatsAppUrl);

    public static NormalizedPhone NormalizeBrazil(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
            return new NormalizedPhone(null, null, null);

        var digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(digits))
            return new NormalizedPhone(null, null, null);

        // Remove trunk prefix '0' (ex: 041 99999-8888 -> 41999998888)
        if ((digits.Length == 11 || digits.Length == 12) && digits.StartsWith('0'))
        {
            digits = digits[1..];
        }

        // Add Brazil country code when missing (10 digits landline or 11 digits mobile)
        if ((digits.Length == 10 || digits.Length == 11) && !digits.StartsWith("55", StringComparison.Ordinal))
        {
            digits = "55" + digits;
        }

        return new NormalizedPhone($"+{digits}", digits, $"https://wa.me/{digits}");
    }
}
