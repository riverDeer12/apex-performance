using System.Text.Json;
using ApexPerformance.API.Constants;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// Push sent together with the low credits email (1 training left in the
/// package) and the no credits email (none left), with the same meaning.
/// Data: "type" package_reminder and "credits" ("1" or "0"); the apps open
/// the client's package.
/// </summary>
public static class PackageReminder
{
    /// <summary>
    /// Credits of the reminder: 1 for the low credits email, 0 for the no
    /// credits email (also when credits went below zero), null for no reminder.
    /// </summary>
    public static int? ReminderCredits(int credits) => credits switch
    {
        1 => 1,
        <= 0 => 0,
        _ => null
    };

    public static Dictionary<string, string> Data(int credits)
    {
        var data = PushNotificationTypes.Data(PushNotificationTypes.PackageReminder);
        data["credits"] = credits.ToString();
        return data;
    }

    /// <summary>
    /// Whether to send the reminder. <paramref name="onlyIfNew"/> is for the
    /// no credits email that goes out on every booking without credits (and
    /// every week's recurring appointments): the push is sent once, not again
    /// while the client's last package reminder is the same one.
    /// <paramref name="lastData"/> is the data of the client's last package
    /// reminder in the notifications list, null when there is none.
    /// </summary>
    public static bool ShouldSend(int credits, bool onlyIfNew, string? lastData)
        => !onlyIfNew || LastCredits(lastData) != credits;

    public static int? LastCredits(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return null;

        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(data);
            return values is not null && values.TryGetValue("credits", out var value) &&
                   int.TryParse(value, out var credits)
                ? credits
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
