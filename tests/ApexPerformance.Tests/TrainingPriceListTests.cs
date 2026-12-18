using ApexPerformance.API.Features.PriceLists;

namespace ApexPerformance.Tests;

public class TrainingPriceListTests
{
    [Fact]
    public void Packages_cost_what_the_landing_page_shows_and_anchor_prices_are_the_same()
    {
        Assert.Equal(new[] { (8, 280m, 280m), (10, 320m, 320m), (12, 360m, 360m) },
            TrainingPriceListService.Packages.Select(x => (x.Trainings, x.Price, x.AnchorPrice!.Value)));
        Assert.Equal(TrainingPriceListService.Packages.Count,
            TrainingPriceListService.Packages.Select(x => x.Code).Distinct().Count());
    }

    [Fact]
    public void Row_has_price_per_training_and_the_anchor_price()
    {
        var package = TrainingPriceListService.Packages[0];

        var csv = PriceListCsv.Build([TrainingPriceListService.ToRow(package, 260m)], "2.5.2025.");

        Assert.Equal(
            "Paket 8 treninga;APX-PT-08;Apex Performance;8;trening;280,00;35,00;;260,00;280,00;;Personalni treninzi",
            csv.Split("\r\n")[1]);
    }

    [Fact]
    public void Anchor_prices_differ_when_the_last_file_has_other_anchor_prices()
    {
        var current = PriceListCsv.Build(
            TrainingPriceListService.Packages.Select(x => TrainingPriceListService.ToRow(x, x.Price)), "10.9.2026.");
        var other = PriceListCsv.Build(
            TrainingPriceListService.Packages.Select(x => TrainingPriceListService.ToRow(x with { AnchorPrice = 1m }, x.Price)),
            "10.9.2026.");

        Assert.False(TrainingPriceListService.AnchorPricesDiffer(current));
        Assert.True(TrainingPriceListService.AnchorPricesDiffer(other));
        Assert.True(TrainingPriceListService.AnchorPricesDiffer(""));
    }

    [Fact]
    public void Lowest_price_takes_published_prices_of_current_packages_only()
    {
        var lowest = TrainingPriceListService.LowestPrices(
            new Dictionary<string, decimal> { ["A"] = 280m, ["B"] = 320m },
            [new() { ["A"] = 260m, ["OLD"] = 1m }, new() { ["A"] = 270m, ["B"] = 330m }]);

        Assert.Equal(260m, lowest["A"]);
        Assert.Equal(320m, lowest["B"]);
        Assert.False(lowest.ContainsKey("OLD"));
    }

    [Fact]
    public void Prices_differ_on_new_price_new_package_or_removed_package()
    {
        var last = new Dictionary<string, decimal> { ["A"] = 280m, ["B"] = 320m };

        Assert.False(TrainingPriceListService.PricesDiffer(new Dictionary<string, decimal>(last), last));
        Assert.True(TrainingPriceListService.PricesDiffer(new Dictionary<string, decimal> { ["A"] = 290m, ["B"] = 320m }, last));
        Assert.True(TrainingPriceListService.PricesDiffer(new Dictionary<string, decimal> { ["A"] = 280m }, last));
        Assert.True(TrainingPriceListService.PricesDiffer(
            new Dictionary<string, decimal> { ["A"] = 280m, ["B"] = 320m, ["C"] = 360m }, last));
    }
}
