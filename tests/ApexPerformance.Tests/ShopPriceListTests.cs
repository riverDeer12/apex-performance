using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.PriceLists;
using ApexPerformance.API.Features.Shop;

namespace ApexPerformance.Tests;

public class ShopPriceListTests
{
    private static ShopProduct Product(decimal price = 29.9m, decimal? anchor = 32m, string? code = "APX-TS-01",
        string? brand = null, string? barcode = "3850000000002")
        => new()
        {
            Name = "Majica Apex", Slug = "majica-apex", Description = "Pamuk", Category = "Majice",
            Price = price, AnchorPrice = anchor, Code = code, Brand = brand, Barcode = barcode
        };

    [Fact]
    public void Row_has_one_piece_with_default_brand_and_anchor_price()
    {
        var csv = PriceListCsv.Build([ShopPriceListService.ToRow(Product(), 27.5m)], "2.5.2025.");

        Assert.Equal("Majica Apex;APX-TS-01;Apex Performance;1;kom;29,90;29,90;;27,50;32,00;3850000000002;Majice",
            csv.Split("\r\n")[1]);
    }

    [Fact]
    public void Missing_code_is_the_slug_and_missing_anchor_price_is_empty()
    {
        var csv = PriceListCsv.Build(
            [ShopPriceListService.ToRow(Product(anchor: null, code: " ", brand: "Nike", barcode: null), 29.9m)],
            "2.5.2025.");

        Assert.Equal("Majica Apex;MAJICA-APEX;Nike;1;kom;29,90;29,90;;29,90;;;Majice", csv.Split("\r\n")[1]);
    }

    [Fact]
    public void Lowest_price_takes_published_prices_of_known_products_only()
    {
        var shirt = Guid.NewGuid();
        var hoodie = Guid.NewGuid();
        var removed = Guid.NewGuid();

        var lowest = ShopPriceListService.LowestPrices(
            new Dictionary<Guid, decimal> { [shirt] = 30m, [hoodie] = 60m },
            [
                new() { [shirt] = 25m, [removed] = 1m },
                new() { [shirt] = 28m, [hoodie] = 65m }
            ]);

        Assert.Equal(25m, lowest[shirt]);
        Assert.Equal(60m, lowest[hoodie]);
        Assert.False(lowest.ContainsKey(removed));
    }

    [Fact]
    public void Prices_differ_on_new_price_new_product_or_removed_product()
    {
        var shirt = Guid.NewGuid();
        var hoodie = Guid.NewGuid();
        var last = new Dictionary<Guid, decimal> { [shirt] = 30m, [hoodie] = 60m };

        Assert.False(ShopPriceListService.PricesDiffer(new Dictionary<Guid, decimal>(last), last));
        Assert.True(ShopPriceListService.PricesDiffer(new Dictionary<Guid, decimal> { [shirt] = 29m, [hoodie] = 60m }, last));
        Assert.True(ShopPriceListService.PricesDiffer(new Dictionary<Guid, decimal> { [shirt] = 30m }, last));
        Assert.True(ShopPriceListService.PricesDiffer(
            new Dictionary<Guid, decimal> { [shirt] = 30m, [hoodie] = 60m, [Guid.NewGuid()] = 10m }, last));
    }

    [Fact]
    public void Anchor_price_is_optional_and_not_negative()
    {
        var request = new SaveShopProductRequest("Majica", null, "Opis", "Majice", 29.9m, true, 0,
            [new ShopAdminVariantDto(null, "M", null, 3)], AnchorPrice: -1);

        Assert.False(new SaveShopProductValidator().Validate(request).IsValid);
        Assert.True(new SaveShopProductValidator().Validate(request with { AnchorPrice = null }).IsValid);
        Assert.True(new SaveShopProductValidator().Validate(request with { AnchorPrice = 0, Code = "" }).IsValid);
    }
}
