using System.Text.RegularExpressions;

namespace ApexPerformance.Tests;

/// <summary>
/// Conventions checked in the API's source code. GET must not change anything: browsers,
/// proxies and apps may repeat or prefetch it, so an action behind GET can run twice.
/// </summary>
public partial class ApiConventionTests
{
    // Routes that still take GET next to POST, for app versions released before December 2026.
    // When those are gone: remove Http.GET from these endpoints and this list.
    private static readonly string[] OldAppRoutes =
    [
        "api/appointments/approve/{id}", "api/appointments/decline/{id}", "api/appointments/cancel/{id}",
        "api/appointments/progress/{id}", "api/appointment-requests/approve/{id}",
        "api/appointment-requests/decline/{id}", "api/appointment-requests/join/{id}",
        "api/recurring-appointments/generate-next-week", "api/recurring-appointments/{id}/activity",
        "api/time-slots/{timeSlotId}/coach/{coachId}/activity", "api/products/{id}/activity",
        "api/authentication/mail-confirmation", "api/test",
    ];

    // GETs that change something on purpose:
    // - the order page after Stripe confirms the payment (the same as the webhook does, safe to repeat);
    // - ReViv Plus: Stripe sends the buyer's browser to this address after paying.
    private static readonly string[] IntendedGets =
    [
        "api/shop/orders/{id}",
        "api/shipping-providers/box-now/reviv-plus/create-order/{sessionId}",
    ];

    private static string FeaturesFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "ApexPerformance.API")))
            folder = folder.Parent;

        Assert.NotNull(folder);
        return Path.Combine(folder!.FullName, "src", "ApexPerformance.API", "Features");
    }

    [GeneratedRegex(@"Get\(""(?<route>[^""]+)""\)")]
    private static partial Regex GetRoute();

    [GeneratedRegex(@"class \w+\s*:\s*\w*Endpoint")]
    private static partial Regex EndpointClass();

    [GeneratedRegex(@"SaveChanges|ExecuteUpdate|ExecuteDelete|BackgroundJob\.(Enqueue|Schedule)")]
    private static partial Regex ChangesData();

    [Fact]
    public void Endpoints_that_change_data_are_not_get_only()
    {
        var offenders = new List<string>();

        foreach (var file in Directory.GetFiles(FeaturesFolder(), "*.cs", SearchOption.AllDirectories))
        {
            var code = File.ReadAllText(file);

            // Files with one endpoint: its handler is the whole file.
            if (EndpointClass().Matches(code).Count != 1 || !ChangesData().IsMatch(code))
                continue;

            foreach (Match get in GetRoute().Matches(code))
            {
                var route = get.Groups["route"].Value;
                if (!IntendedGets.Contains(route))
                    offenders.Add($"{Path.GetFileName(file)}: GET {route}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Old_app_routes_take_post_and_still_get()
    {
        var code = string.Join("\n", Directory.GetFiles(FeaturesFolder(), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));

        foreach (var route in OldAppRoutes)
        {
            var at = code.IndexOf($"Routes(\"{route}\")", StringComparison.Ordinal);
            Assert.True(at >= 0, $"{route} is not declared with Routes(...)");

            // Verbs(...) is on the line before Routes(...).
            var verbs = code[code.LastIndexOf("Verbs(", at, StringComparison.Ordinal)..at];
            Assert.Contains("Http.POST", verbs);
            Assert.Contains("Http.GET", verbs);
        }
    }
}
