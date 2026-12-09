using ApexPerformance.API.Constants;

namespace ApexPerformance.Tests;

public class PushTextsTests
{
    [Theory]
    [InlineData("hr", "hr")]
    [InlineData("en-US", "en")]
    [InlineData("IT", "it")]
    [InlineData(" de-AT ", "de")]
    [InlineData("fr", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Language_codes_are_normalized(string? language, string? expected)
    {
        Assert.Equal(expected, PushTexts.Normalize(language));
    }

    [Fact]
    public void Each_language_gets_its_own_text_with_the_sender()
    {
        var texts = new[] { PushTexts.Croatian, PushTexts.English, PushTexts.Italian, PushTexts.German }
            .Select(language => PushTexts.ChatMessage(language, "Gabriel"))
            .ToList();

        Assert.Equal(4, texts.Select(x => x.Title).Distinct().Count());
        Assert.All(texts, text => Assert.Contains("Gabriel", text.Body));
        Assert.Equal("Nova poruka", texts[0].Title);
        Assert.Equal("New message", texts[1].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("en-US")]
    public void Unknown_language_falls_back_to_croatian(string language)
    {
        // Callers normalize first; anything else gets the app's main language.
        Assert.Equal(PushTexts.ChatMessage(PushTexts.Croatian, "Ana"), PushTexts.ChatMessage(language, "Ana"));
    }

    [Fact]
    public void Texts_are_never_empty()
    {
        foreach (var language in new[] { PushTexts.Croatian, PushTexts.English, PushTexts.Italian, PushTexts.German })
        {
            foreach (var text in new[]
                     {
                         PushTexts.BodyMeasurement(language), PushTexts.Training(language, "Snaga"),
                         PushTexts.TrainingUpdated(language, "Snaga"), PushTexts.MonthlyReview(language),
                         PushTexts.ClientGoal(language), PushTexts.AppointmentRequested(language),
                         PushTexts.CancelationRequest(language, "Ana"), PushTexts.JoinRequest(language, "Ana"),
                         PushTexts.MonthlyReviewReminder(language, 3),
                     })
            {
                Assert.False(string.IsNullOrWhiteSpace(text.Title));
                Assert.False(string.IsNullOrWhiteSpace(text.Body));
            }
        }
    }
}
