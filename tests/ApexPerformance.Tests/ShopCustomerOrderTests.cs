using System.Text.Json;
using ApexPerformance.API.Features.Shop;

namespace ApexPerformance.Tests;

/// <summary>
/// The order page after Stripe and "Moje narudžbe" are open to whoever has the link or the
/// login, so they get the customer's view of the order, not the administration's.
/// </summary>
public class ShopCustomerOrderTests
{
    private static string[] Fields<T>() => typeof(T).GetProperties().Select(x => x.Name).ToArray();

    [Fact]
    public void Customers_do_not_get_the_shops_internal_data()
    {
        var customer = Fields<ShopCustomerOrderResponse>();

        foreach (var internalField in new[]
                 {
                     nameof(ShopOrderResponse.CustomerPhone), nameof(ShopOrderResponse.BoxNowLockerId),
                     nameof(ShopOrderResponse.HasStockIssue), nameof(ShopOrderResponse.HasFraudWarning),
                     nameof(ShopOrderResponse.DisputeStatus), nameof(ShopOrderResponse.DisputedAt),
                     nameof(ShopOrderResponse.RefundedAt),
                 })
            Assert.DoesNotContain(internalField, customer);
    }

    [Fact]
    public void Customers_get_everything_the_order_page_shows()
    {
        // Fields of Order in the shop (src/app/core/models.ts of apex-performance-webshop).
        var shown = new[]
        {
            "Id", "Number", "Status", "CustomerName", "CustomerEmail", "Subtotal", "PromoCode", "Discount",
            "ClientDiscountPercent", "ShippingPrice", "Total", "CreatedAt", "PaidAt", "ShippedAt", "BoxNowParcelId",
            "BoxNowLockerAddress", "BoxNowLockerPostalCode", "Items",
        };

        Assert.Empty(shown.Except(Fields<ShopCustomerOrderResponse>()));
    }

    [Fact]
    public void Customer_order_is_sent_with_the_names_the_shop_reads()
    {
        var order = new ShopCustomerOrderResponse(Guid.NewGuid(), "AP-261209-4821", "Paid", "Ana", "ana@example.com",
            25, null, 0, null, 3.5m, 28.5m, "Ulica 1", "10000", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            null, 0, [new ShopOrderItemResponse("Majica", "M / Crna", 25, 0, 1)]);

        var json = JsonSerializer.Serialize(order, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"boxNowLockerAddress\":\"Ulica 1\"", json);
        Assert.Contains("\"paidAt\":", json);
        Assert.DoesNotContain("customerPhone", json);
    }
}
