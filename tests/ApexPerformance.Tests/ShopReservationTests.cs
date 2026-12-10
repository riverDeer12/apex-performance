using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Shop;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApexPerformance.Tests;

/// <summary>
/// A checkout being paid holds its pieces, so two customers can't buy the last piece at once.
/// </summary>
public class ShopReservationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static ApexPerformanceContext Database()
    {
        var (user, _) = RecordingProxy<ICurrentUserService>.Create();
        var options = new DbContextOptionsBuilder<ApexPerformanceContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApexPerformanceContext(options, user);
    }

    private static ShopProductVariant Variant(ApexPerformanceContext db, int stock)
    {
        var product = new ShopProduct
        {
            Name = "Majica", Slug = "majica-" + Guid.NewGuid().ToString("N")[..6], Description = "", Category = "Majice",
            Price = 25, IsActive = true,
        };
        var variant = new ShopProductVariant { Id = Guid.NewGuid(), Product = product, Size = "M", Color = "Crna", Stock = stock };
        product.Variants.Add(variant);
        db.ShopProducts.Add(product);
        db.SaveChanges();
        return variant;
    }

    private static void Order(ApexPerformanceContext db, ShopProductVariant variant, int quantity, string status,
        TimeSpan age)
    {
        var order = new ShopOrder
        {
            Number = "AP-" + Guid.NewGuid().ToString("N")[..8], Status = status, BoxNowLockerId = "1",
            BoxNowLockerAddress = "Ulica 1", BoxNowLockerPostalCode = "10000",
        };
        order.Items.Add(new ShopOrderItem
        {
            VariantId = variant.Id, ProductName = "Majica", UnitPrice = 25, Quantity = quantity,
        });
        db.ShopOrders.Add(order);
        db.SaveChanges();

        // Saving sets CreatedAt to now; the test moves it back.
        order.CreatedAt = Now - age;
        db.SaveChanges();
    }

    [Fact]
    public async Task Checkouts_being_paid_hold_their_pieces()
    {
        using var db = Database();
        var variant = Variant(db, stock: 3);
        Order(db, variant, 2, ShopOrderStatuses.Pending, TimeSpan.FromMinutes(10));
        Order(db, variant, 1, ShopOrderStatuses.Pending, TimeSpan.FromMinutes(50));

        var held = await ShopReservations.HeldAsync(db, null, Now, CancellationToken.None);

        Assert.Equal(3, held[variant.Id]);
        Assert.Equal(0, ShopReservations.Available(variant.Stock, held, variant.Id));
    }

    [Fact]
    public async Task Paid_cancelled_and_expired_checkouts_hold_nothing()
    {
        using var db = Database();
        var variant = Variant(db, stock: 1);
        Order(db, variant, 1, ShopOrderStatuses.Paid, TimeSpan.FromMinutes(5));
        Order(db, variant, 1, ShopOrderStatuses.Cancelled, TimeSpan.FromMinutes(5));
        // The Stripe link lasts an hour: an older pending checkout can't be paid any more.
        Order(db, variant, 1, ShopOrderStatuses.Pending, ShopReservations.HeldFor + TimeSpan.FromMinutes(1));

        var held = await ShopReservations.HeldAsync(db, null, Now, CancellationToken.None);

        Assert.False(held.ContainsKey(variant.Id));
        Assert.Equal(1, ShopReservations.Available(variant.Stock, held, variant.Id));
    }

    [Fact]
    public void Holds_last_longer_than_the_stripe_link()
    {
        Assert.True(ShopReservations.HeldFor > TimeSpan.FromHours(1));
        Assert.True(ShopReservations.HeldFor < TimeSpan.FromHours(2));
    }

    [Fact]
    public void Available_never_goes_below_zero()
    {
        var id = Guid.NewGuid();
        Assert.Equal(0, ShopReservations.Available(1, new Dictionary<Guid, int> { [id] = 3 }, id));
        Assert.Equal(5, ShopReservations.Available(5, new Dictionary<Guid, int>(), id));
    }

    [Fact]
    public async Task Shop_shows_a_held_last_piece_as_sold_out_and_counts_few_left_without_held_ones()
    {
        using var db = Database();
        var last = Variant(db, stock: 1);
        var few = Variant(db, stock: 5);
        Order(db, last, 1, ShopOrderStatuses.Pending, TimeSpan.FromMinutes(1));
        Order(db, few, 3, ShopOrderStatuses.Pending, TimeSpan.FromMinutes(1));

        var held = await ShopReservations.HeldAsync(db, null, Now, CancellationToken.None);

        var lastVariant = Assert.Single(ShopCatalog.ToResponse(last.Product, held).Variants);
        Assert.False(lastVariant.InStock);
        Assert.Null(lastVariant.FewLeft);

        var fewVariant = Assert.Single(ShopCatalog.ToResponse(few.Product, held).Variants);
        Assert.True(fewVariant.InStock);
        Assert.Equal(2, fewVariant.FewLeft);
    }

    [Fact]
    public async Task Checkout_of_a_piece_held_by_another_customer_is_refused()
    {
        using var db = Database();
        var variant = Variant(db, stock: 1);
        Order(db, variant, 1, ShopOrderStatuses.Pending, TimeSpan.FromMinutes(2));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Stripe:ApexPerformance:SecretKey"] = "sk_test_unused" })
            .Build();
        var (environment, _) = RecordingProxy<IHostEnvironment>.Create();
        var (user, _) = RecordingProxy<ICurrentUserService>.Create();
        var endpoint = Factory.Create<ShopCheckoutEndpoint>(db, new ShopSettings(configuration, environment, db),
            NullLogger<ShopCheckoutEndpoint>.Instance, user);

        var error = await Assert.ThrowsAsync<ValidationFailureException>(() => endpoint.HandleAsync(
            new ShopCheckoutRequest([new ShopCartItemDto(variant.Id, 1)], "1", "Ulica 1", "10000", null),
            CancellationToken.None));

        Assert.Contains(error.Failures!, x => x.ErrorMessage == ErrorCodes.OutOfStock);
        // Nothing new was ordered.
        Assert.Equal(1, db.ShopOrders.Count());
    }
}
