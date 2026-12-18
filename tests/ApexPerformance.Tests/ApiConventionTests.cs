using System.Text.RegularExpressions;

namespace ApexPerformance.Tests;

/// <summary>
/// Conventions checked in the API's source code. GET must not change anything: browsers,
/// proxies and apps may repeat or prefetch it, so an action behind GET can run twice.
/// </summary>
public partial class ApiConventionTests
{
    // Routes that took GET next to POST for old app versions until December 2026; now only POST.
    private static readonly string[] FormerGetRoutes =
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
    public void Former_get_routes_take_only_post()
    {
        var code = string.Join("\n", Directory.GetFiles(FeaturesFolder(), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));

        foreach (var route in FormerGetRoutes)
        {
            var at = code.IndexOf($"Routes(\"{route}\")", StringComparison.Ordinal);
            Assert.True(at >= 0, $"{route} is not declared with Routes(...)");

            // Verbs(...) is on the line before Routes(...).
            var verbs = code[code.LastIndexOf("Verbs(", at, StringComparison.Ordinal)..at];
            Assert.Contains("Http.POST", verbs);
            Assert.DoesNotContain("Http.GET", verbs);
        }
    }

    [Fact]
    public void No_endpoint_takes_get_next_to_post()
    {
        var offenders = Directory.GetFiles(FeaturesFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("Http.GET"))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }
}
