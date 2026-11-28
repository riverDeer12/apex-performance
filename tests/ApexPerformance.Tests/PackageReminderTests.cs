using System.Text.Json;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Utilities;

namespace ApexPerformance.Tests;

public class PackageReminderTests
{
    [Fact]
    public void Only_one_or_no_credits_left_are_reminded()
    {
        Assert.Equal(1, PackageReminder.ReminderCredits(1));
        Assert.Equal(0, PackageReminder.ReminderCredits(0));
        // Booked without credits, credits below zero: the no credits email.
        Assert.Equal(0, PackageReminder.ReminderCredits(-2));
        Assert.Null(PackageReminder.ReminderCredits(2));
        Assert.Null(PackageReminder.ReminderCredits(12));
    }

    [Fact]
    public void Data_has_the_type_and_the_credits()
    {
        var data = PackageReminder.Data(1);

        Assert.Equal("package_reminder", data["type"]);
        Assert.Equal("1", data["credits"]);
        Assert.Equal("0", PackageReminder.Data(0)["credits"]);
    }

    [Fact]
    public void Texts_say_what_the_emails_say_in_every_language()
    {
        var low = PushTexts.PackageReminder(PushTexts.Croatian, 1);
        Assert.Equal("Paket uskoro istječe", low.Title);
        Assert.Contains("1 trening", low.Body);

        var none = PushTexts.PackageReminder(PushTexts.Croatian, 0);
        Assert.Equal("Paket je istekao", none.Title);
        Assert.Contains("Nemaš više treninga", none.Body);

        Assert.Equal("Package running out", PushTexts.PackageReminder(PushTexts.English, 1).Title);
        Assert.Equal("Package used up", PushTexts.PackageReminder(PushTexts.English, 0).Title);
        Assert.Equal("Pacchetto in esaurimento", PushTexts.PackageReminder(PushTexts.Italian, 1).Title);
        Assert.Equal("Pacchetto esaurito", PushTexts.PackageReminder(PushTexts.Italian, 0).Title);
        Assert.Equal("Paket läuft bald ab", PushTexts.PackageReminder(PushTexts.German, 1).Title);
        Assert.Equal("Paket aufgebraucht", PushTexts.PackageReminder(PushTexts.German, 0).Title);

        // Not supported: Croatian, the app's main language.
        Assert.Equal(low, PushTexts.PackageReminder("fr", 1));

        foreach (var language in new[] { PushTexts.Croatian, PushTexts.English, PushTexts.Italian, PushTexts.German })
        {
            Assert.Contains("1", PushTexts.PackageReminder(language, 1).Body);
            Assert.NotEqual(PushTexts.PackageReminder(language, 1), PushTexts.PackageReminder(language, 0));
        }
    }

    [Fact]
    public void Reminders_of_new_events_are_always_sent()
    {
        var lastLow = JsonSerializer.Serialize(PackageReminder.Data(1));

        // Credits dropped to 1 again after a top up: a new event.
        Assert.True(PackageReminder.ShouldSend(1, onlyIfNew: false, lastLow));
        Assert.True(PackageReminder.ShouldSend(0, onlyIfNew: false, null));
    }

    [Fact]
    public void Repeated_no_credits_email_sends_the_push_once()
    {
        var lastNone = JsonSerializer.Serialize(PackageReminder.Data(0));
        var lastLow = JsonSerializer.Serialize(PackageReminder.Data(1));

        // First booking without credits.
        Assert.True(PackageReminder.ShouldSend(0, onlyIfNew: true, null));
        Assert.True(PackageReminder.ShouldSend(0, onlyIfNew: true, lastLow));
        // The next booking (or week) without credits.
        Assert.False(PackageReminder.ShouldSend(0, onlyIfNew: true, lastNone));
    }

    [Fact]
    public void Last_credits_are_read_from_the_kept_data()
    {
        Assert.Equal(1, PackageReminder.LastCredits("{\"type\":\"package_reminder\",\"credits\":\"1\"}"));
        Assert.Equal(0, PackageReminder.LastCredits("{\"type\":\"package_reminder\",\"credits\":\"0\"}"));
        Assert.Null(PackageReminder.LastCredits("{\"type\":\"package_reminder\"}"));
        Assert.Null(PackageReminder.LastCredits("not json"));
        Assert.Null(PackageReminder.LastCredits(null));
    }
}
