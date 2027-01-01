using System.Text;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Infrastructure.Telegram;

namespace BountyHunter.Tests;

public sealed class TelegramCardFormatterTests
{
    [Fact]
    public void FormatLeadCard_EscapesHtmlContent()
    {
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            Source = LeadSource.RedditRss,
            Title = "[Hiring] <script>alert(1)</script> & API",
            SummaryPt = "Precisa de dev C# & SQL",
            PitchDraft = "Use <meta name=\"viewport\">",
            AiScore = 82,
            Url = "https://reddit.com/r/forhire/abc?a=1&b=2",
            ContactInfo = "u/buyer"
        };

        var html = TelegramCardFormatter.FormatLeadCard(lead);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("C# &amp; SQL", html);
        Assert.Contains("&lt;meta name=&quot;viewport&quot;&gt;", html);
    }

    [Fact]
    public void CallbackData_StaysUnder64Bytes_AndRoundTrips()
    {
        var leadId = Guid.NewGuid();
        string[] actions =
        [
            TelegramCardFormatter.ActionContact,
            TelegramCardFormatter.ActionRegen,
            TelegramCardFormatter.ActionIgnore,
            TelegramCardFormatter.ActionWon,
            TelegramCardFormatter.ActionSnooze,
            TelegramCardFormatter.ActionLost
        ];

        foreach (var action in actions)
        {
            var data = TelegramCardFormatter.BuildCallbackData(action, leadId);
            Assert.True(Encoding.UTF8.GetByteCount(data) <= 64);

            var ok = TelegramCardFormatter.TryParseCallbackData(data, out var parsedAction, out var parsedId);
            Assert.True(ok);
            Assert.Equal(action, parsedAction);
            Assert.Equal(leadId, parsedId);
        }
    }
}
