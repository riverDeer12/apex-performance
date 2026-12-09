using ApexPerformance.API.Features.Authentication;
using ApexPerformance.API.Features.Chat;
using ApexPerformance.API.Shared.Extensions;

namespace ApexPerformance.Tests;

public class ValidationAndDatesTests
{
    // Login -----------------------------------------------------------------------------

    [Fact]
    public void Login_needs_username_and_password()
    {
        var validator = new LoginRequestValidator();

        Assert.True(validator.Validate(new LoginRequest("ana@example.com", "x", false)).IsValid);
        Assert.False(validator.Validate(new LoginRequest("", "x", false)).IsValid);
        Assert.False(validator.Validate(new LoginRequest("ana@example.com", "", true)).IsValid);
    }

    // Chat message ------------------------------------------------------------------

    [Fact]
    public void Chat_message_needs_text_unless_a_workout_is_shared()
    {
        var validator = new SendMessageValidator();

        Assert.True(validator.Validate(new SendMessageRequest("Bok")).IsValid);
        Assert.True(validator.Validate(new SendMessageRequest(null, Guid.NewGuid())).IsValid);
        Assert.False(validator.Validate(new SendMessageRequest(null)).IsValid);
        Assert.False(validator.Validate(new SendMessageRequest("   ")).IsValid);
    }

    [Fact]
    public void Chat_message_has_at_most_4000_characters()
    {
        var validator = new SendMessageValidator();

        Assert.True(validator.Validate(new SendMessageRequest(new string('a', 4000))).IsValid);
        Assert.False(validator.Validate(new SendMessageRequest(new string('a', 4001))).IsValid);
        Assert.False(validator.Validate(new SendMessageRequest(new string('a', 4001), Guid.NewGuid())).IsValid);
    }

    // Dates ---------------------------------------------------------------------------

    [Fact]
    public void Date_and_time_are_combined_in_utc()
    {
        var date = new DateTimeOffset(2026, 3, 29, 23, 30, 0, TimeSpan.FromHours(2));

        var combined = DateExtensions.CombineDateAndTime(date, new TimeOnly(7, 15, 30));

        Assert.Equal(new DateTimeOffset(2026, 3, 29, 7, 15, 30, TimeSpan.Zero), combined);
    }

    [Theory]
    [InlineData(DayOfWeek.Tuesday, 2026, 12, 15)] // from Wednesday 9 Dec: next Tuesday
    [InlineData(DayOfWeek.Thursday, 2026, 12, 10)]
    [InlineData(DayOfWeek.Wednesday, 2026, 12, 16)] // same day: one week later
    public void Next_date_of_a_day_is_always_after_the_start(DayOfWeek day, int year, int month, int dayOfMonth)
    {
        Assert.Equal(new DateTime(year, month, dayOfMonth),
            DateExtensions.GetNextDateOfDay(day, new DateTime(2026, 12, 9)));
    }

    [Fact]
    public void Next_weekday_is_within_the_next_seven_days()
    {
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var next = DateExtensions.GetNextWeekday(day);
            var days = (next.Date - DateTime.Today).TotalDays;

            Assert.Equal(day, next.DayOfWeek);
            Assert.InRange(days, 1, 7);
        }
    }
}
