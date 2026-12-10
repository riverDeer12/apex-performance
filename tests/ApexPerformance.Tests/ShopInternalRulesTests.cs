using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Shop;

namespace ApexPerformance.Tests;

/// <summary>
/// Internal shop rules (visible to the tests through InternalsVisibleTo):
/// promo code and client discounts, counted visit paths, order labels and responses.
/// </summary>
public class ShopInternalRulesTests
{
    private static readonly Guid Shirt = Guid.NewGuid();
    private static readonly Guid Shaker = Guid.NewGuid();

    private static ShopPromoCode Promo(string type, decimal value, params Guid[] products)
    {
        var promo = new ShopPromoCode { Code = "APEX10", DiscountType = type, DiscountValue = value };
        foreach (var product in products)
            promo.Products.Add(new ShopPromoCodeProduct { ProductId = product });
        return promo;
    }

    // Promo codes ---------------------------------------------------------------------

    [Theory]
    [InlineData(" apex10 ", "APEX10")]
    [InlineData("Ljeto-2026", "LJETO-2026")]
    [InlineData("APEX10", "APEX10")]
    public void Promo_code_is_compared_trimmed_and_in_capitals(string typed, string normalized)
    {
        Assert.Equal(normalized, ShopPromo.Normalize(typed));
    }

    [Theory]
    [InlineData(10, 25.00, 2.50)]
    [InlineData(15, 19.99, 3.00)] // 2.9985 rounds to 3.00
    [InlineData(33, 0.05, 0.02)] // 0.0165 rounds to 0.02
    [InlineData(12.5, 10.00, 1.25)]
    [InlineData(100, 39.90, 39.90)]
    [InlineData(150, 39.90, 39.90)] // never more than the price
    public void Percent_code_takes_a_rounded_part_of_each_piece(decimal percent, decimal price, decimal discount)
    {
        Assert.Equal(discount, ShopPromo.UnitDiscount(Promo(ShopDiscountTypes.Percent, percent), Shirt, price));
    }

    [Fact]
    public void Midpoint_cents_are_rounded_away_from_zero()
    {
        // 5 % of 0.50 is 0.025: banker's rounding would give 0.02.
        Assert.Equal(0.03m, ShopPromo.UnitDiscount(Promo(ShopDiscountTypes.Percent, 5), Shirt, 0.50m));
    }

    [Theory]
    [InlineData(5, 25.00, 5.00)]
    [InlineData(5, 3.50, 3.50)] // at most the price, never below zero
    [InlineData(0, 25.00, 0)]
    public void Amount_code_takes_euros_off_each_piece(decimal amount, decimal price, decimal discount)
    {
        Assert.Equal(discount, ShopPromo.UnitDiscount(Promo(ShopDiscountTypes.Amount, amount), Shirt, price));
    }

    [Fact]
    public void Code_for_some_products_does_not_discount_the_others()
    {
        var promo = Promo(ShopDiscountTypes.Percent, 20, Shirt);

        Assert.Equal(5.00m, ShopPromo.UnitDiscount(promo, Shirt, 25.00m));
        Assert.Equal(0, ShopPromo.UnitDiscount(promo, Shaker, 12.00m));
    }

    [Fact]
    public void Code_without_products_is_for_the_whole_shop()
    {
        var promo = Promo(ShopDiscountTypes.Amount, 2);

        Assert.Equal(2, ShopPromo.UnitDiscount(promo, Shirt, 25.00m));
        Assert.Equal(2, ShopPromo.UnitDiscount(promo, Shaker, 12.00m));
    }

    // Client discount -----------------------------------------------------------------

    [Theory]
    [InlineData(10, 25.00, 2.50)]
    [InlineData(10, 19.99, 2.00)] // 1.999
    [InlineData(15, 0.10, 0.02)] // 0.015, away from zero
    [InlineData(0, 25.00, 0)]
    [InlineData(-5, 25.00, 0)]
    [InlineData(120, 25.00, 25.00)]
    public void Client_discount_is_a_rounded_percent_of_the_price(decimal percent, decimal price, decimal discount)
    {
        Assert.Equal(discount, ShopPromo.ClientUnitDiscount(percent, price));
    }

    // Visits --------------------------------------------------------------------------

    [Theory]
    [InlineData("/", "/")]
    [InlineData("", "/")]
    [InlineData("/kosarica/", "/kosarica")]
    [InlineData("/prijava?povratak=/kosarica", "/prijava")]
    [InlineData("/privatnost#kolacici", "/privatnost")]
    [InlineData("/narudzba/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "/narudzba")]
    [InlineData("/proizvod/majica-apex-crna", "/proizvod/majica-apex-crna")]
    [InlineData("/u-kosaricu/shaker-700-ml", "/u-kosaricu/shaker-700-ml")]
    [InlineData("/favorit/hoodie-xl", "/favorit/hoodie-xl")]
    [InlineData("/favoriti", "/favoriti")]
    [InlineData("/kontakt?narudzba=AP-261209-4821", "/kontakt")]
    public void Shop_pages_are_counted_by_their_path(string path, string counted)
    {
        Assert.Equal(counted, ShopVisitPaths.Normalize(path));
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/proizvod/")]
    [InlineData("/proizvod/Majica")]
    [InlineData("/proizvod/majica/crna")]
    [InlineData("/proizvod/<script>")]
    [InlineData("https://example.com/")]
    public void Other_paths_are_not_counted(string path)
    {
        Assert.Null(ShopVisitPaths.Normalize(path));
    }

    [Fact]
    public void Too_long_product_path_is_not_counted()
    {
        Assert.NotNull(ShopVisitPaths.Normalize("/proizvod/" + new string('a', 180)));
        Assert.Null(ShopVisitPaths.Normalize("/proizvod/" + new string('a', 181)));
    }

    [Theory]
    [InlineData("/u-kosaricu/shaker-700-ml", true)]
    [InlineData("/favorit/hoodie-xl", true)]
    [InlineData("/proizvod/hoodie-xl", false)]
    [InlineData("/kosarica", false)]
    public void Cart_and_heart_are_events_not_pages(string path, bool isEvent)
    {
        Assert.Equal(isEvent, ShopVisitPaths.IsEvent(path));
    }

    // Orders --------------------------------------------------------------------------

    private static ShopOrder Order(string? promoCode = null, decimal? clientPercent = null) => new()
    {
        Number = "AP-261027-4821",
        Status = ShopOrderStatuses.Paid,
        PromoCode = promoCode,
        ClientDiscountPercent = clientPercent,
        BoxNowLockerId = "123",
        BoxNowLockerAddress = "Ilica 1, Zagreb",
        BoxNowLockerPostalCode = "10000",
    };

    [Fact]
    public void Discount_label_names_the_code_and_the_client_discount()
    {
        Assert.Equal("promo kod APEX10 i popust za članove 10 %", ShopOrders.DiscountLabel(Order("APEX10", 10)));
        Assert.Equal("promo kod APEX10", ShopOrders.DiscountLabel(Order("APEX10")));
        Assert.Equal("popust za članove 12.5 %",
            ShopOrders.DiscountLabel(Order(clientPercent: 12.5m)).Replace(',', '.'));
        Assert.Equal("popust", ShopOrders.DiscountLabel(Order()));
    }

    [Fact]
    public void Order_response_keeps_prices_and_items()
    {
        var order = Order("APEX10", 10);
        order.Subtotal = 50m;
        order.Discount = 5m;
        order.ShippingPrice = 3.5m;
        order.Total = 48.5m;
        order.Items.Add(new ShopOrderItem
        {
            ProductName = "Majica", VariantName = "M / Crna", UnitPrice = 25m, UnitDiscount = 2.5m, Quantity = 2
        });

        var response = ShopOrders.ToResponse(order);

        Assert.Equal("AP-261027-4821", response.Number);
        Assert.Equal(ShopOrderStatuses.Paid, response.Status);
        Assert.Equal(50m, response.Subtotal);
        Assert.Equal("APEX10", response.PromoCode);
        Assert.Equal(5m, response.Discount);
        Assert.Equal(3.5m, response.ShippingPrice);
        Assert.Equal(48.5m, response.Total);
        Assert.Equal(10m, response.ClientDiscountPercent);
        var item = Assert.Single(response.Items);
        Assert.Equal(("Majica", "M / Crna", 25m, 2.5m, 2),
            (item.ProductName, item.VariantName, item.UnitPrice, item.UnitDiscount, item.Quantity));
    }
}
