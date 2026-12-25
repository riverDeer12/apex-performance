using ApexPerformance.API.Constants;
using ApexPerformance.API.Utilities;

namespace ApexPerformance.Tests;

/// <summary>
/// A session's "End" ends every training of the session, so it says so: "End session (3)" on the
/// coach's Live Activity and the reminder's category with the session's size for the iOS action.
/// </summary>
public class EndSessionLabelTests
{
    [Theory]
    [InlineData(1, "TRAINING_END_REMINDER")]
    [InlineData(2, "TRAINING_END_REMINDER_SESSION_2")]
    [InlineData(12, "TRAINING_END_REMINDER_SESSION_12")]
    [InlineData(13, "TRAINING_END_REMINDER_SESSION_MANY")]
    public void Reminder_category_says_how_many_trainings_end(int trainings, string category)
        => Assert.Equal(category, TrainingEndReminder.IosCategoryFor(trainings));

    [Theory]
    [InlineData("1.26")]
    [InlineData("1.9")]
    [InlineData(null)]
    [InlineData("beta")]
    public void Older_or_unknown_ios_versions_keep_the_one_category(string? appVersion)
        => Assert.Equal("TRAINING_END_REMINDER", TrainingEndReminder.IosCategoryFor(3, appVersion));

    [Theory]
    [InlineData("1.27")]
    [InlineData("1.30")]
    [InlineData("2.0")]
    public void Newer_ios_versions_get_the_session_category(string appVersion)
        => Assert.Equal("TRAINING_END_REMINDER_SESSION_3", TrainingEndReminder.IosCategoryFor(3, appVersion));

    [Theory]
    [InlineData("hr", "Završi sesiju (3)")]
    [InlineData("en", "End session (3)")]
    [InlineData("it", "Termina sessione (3)")]
    [InlineData("de", "Session beenden (3)")]
    public void Session_end_text_in_every_language(string language, string text)
        => Assert.Equal(text, PushTexts.EndSession(language, 3));
}
