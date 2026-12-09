using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Shop;
using ApexPerformance.API.Shared.Validations;
using Stripe;
using Stripe.Checkout;

namespace ApexPerformance.Tests;

public class ShopRulesTests
{
    // Slugs, names and prices ---------------------------------------------------------

    [Theory]
    [InlineData("Majica Apex – crna!", "majica-apex-crna")]
    [InlineData("  Čarape ŠĆŽĐ đak  ", "carape-sczd-dak")]
    [InlineData("Shaker 700 ml", "shaker-700-ml")]
    [InlineData("---", "")]
    [InlineData("Hoodie / XL", "hoodie-xl")]
    public void Product_names_become_url_slugs(string name, string slug)
    {
        Assert.Equal(slug, ShopSettings.ToSlug(name));
    }

    [Theory]
    [InlineData("M", "Crna", "M / Crna")]
    [InlineData("M", null, "M")]
    [InlineData(null, "Crna", "Crna")]
    [InlineData(" ", "", "")]
    [InlineData(null, null, "")]
    public void Variant_name_is_size_and_colour(string? size, string? color, string expected)
    {
        Assert.Equal(expected, ShopSettings.VariantName(new ShopProductVariant { Size = size, Color = color }));
    }

    [Theory]
    [InlineData(3.5, "3,50 €")]
    [InlineData(0, "0,00 €")]
    [InlineData(29.999, "30,00 €")]
    public void Prices_are_shown_in_croatian_format(double value, string expected)
    {
        Assert.Equal(expected, ShopSettings.FormatPrice((decimal)value).Replace(' ', ' '));
    }

    // Checkout and promo code check -----------------------------------------------

    private static ShopCheckoutRequest Checkout(List<ShopCartItemDto>? items = null, string lockerId = "1234",
        string address = "Ilica 1, Zagreb", string postalCode = "10000", string? promo = null)
        => new(items ?? [new ShopCartItemDto(Guid.NewGuid(), 1)], lockerId, address, postalCode, promo);

    [Fact]
    public void Valid_checkout_passes_validation()
    {
        Assert.True(new ShopCheckoutValidator().Validate(Checkout(promo: "APEX10")).IsValid);
    }

    [Fact]
    public void Cart_and_boxnow_locker_are_required()
    {
        var result = new ShopCheckoutValidator().Validate(Checkout(items: [], lockerId: "", address: "", postalCode: ""));

        Assert.Equal(
            new[]
            {
                nameof(ShopCheckoutRequest.BoxNowLockerAddress), nameof(ShopCheckoutRequest.BoxNowLockerId),
                nameof(ShopCheckoutRequest.BoxNowLockerPostalCode), nameof(ShopCheckoutRequest.Items)
            },
            result.Errors.Select(x => x.PropertyName).Distinct().Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-1)]
    public void Quantity_must_be_between_1_and_20(int quantity)
    {
        Assert.False(new ShopCheckoutValidator()
            .Validate(Checkout([new ShopCartItemDto(Guid.NewGuid(), quantity)])).IsValid);
        Assert.False(new ShopPromoCheckValidator()
            .Validate(new ShopPromoCheckRequest("APEX10", [new ShopCartItemDto(Guid.NewGuid(), quantity)])).IsValid);
    }

    [Fact]
    public void Same_variant_twice_in_the_cart_is_rejected()
    {
        var variant = Guid.NewGuid();

        Assert.False(new ShopCheckoutValidator()
            .Validate(Checkout([new ShopCartItemDto(variant, 1), new ShopCartItemDto(variant, 2)])).IsValid);
    }

    [Fact]
    public void Cart_has_at_most_30_lines()
    {
        var items = Enumerable.Range(0, 31).Select(_ => new ShopCartItemDto(Guid.NewGuid(), 1)).ToList();

        Assert.False(new ShopCheckoutValidator().Validate(Checkout(items)).IsValid);
        Assert.True(new ShopCheckoutValidator().Validate(Checkout(items.Take(30).ToList())).IsValid);
    }

    [Fact]
    public void Promo_code_check_needs_a_code()
    {
        Assert.False(new ShopPromoCheckValidator()
            .Validate(new ShopPromoCheckRequest("", [new ShopCartItemDto(Guid.NewGuid(), 1)])).IsValid);
        Assert.False(new ShopPromoCheckValidator()
            .Validate(new ShopPromoCheckRequest(new string('A', 41), [new ShopCartItemDto(Guid.NewGuid(), 1)])).IsValid);
    }

    // Contact form ----------------------------------------------------------------------

    [Fact]
    public void Contact_form_needs_name_email_and_message()
    {
        var validator = new ShopContactValidator();

        Assert.True(validator.Validate(new ShopContactRequest("Ana", "ana@example.com", "Pitanje", null, null)).IsValid);

        var result = validator.Validate(new ShopContactRequest("", "ana", "", new string('1', 41), null));
        Assert.Equal(
            new[] { "Email", "Message", "Name", "OrderNumber" },
            result.Errors.Select(x => x.PropertyName).Distinct().Order());
    }

    // Stripe: customer outside the EU -----------------------------------------------

    private static Session Session(string? country, string? customerCountry = null) => new()
    {
        CustomerDetails = country is null ? null : new SessionCustomerDetails { Address = new Address { Country = country } },
        Customer = customerCountry is null ? null : new Customer { Address = new Address { Country = customerCountry } }
    };

    [Theory]
    [InlineData("HR", false)]
    [InlineData("de", false)]
    [InlineData(" IT ", false)]
    [InlineData("RS", true)]
    [InlineData("US", true)]
    [InlineData("GB", true)]
    public void Customers_outside_the_eu_are_recognised(string country, bool outside)
    {
        Assert.Equal(outside, PaymentValidations.IsOutsideEu(Session(country)));
    }

    [Fact]
    public void Customer_address_is_used_when_checkout_details_have_none()
    {
        Assert.True(PaymentValidations.IsOutsideEu(Session(null, "CH")));
    }

    [Fact]
    public void Unknown_country_counts_as_inside_the_eu()
    {
        Assert.False(PaymentValidations.IsOutsideEu(Session(null)));
        Assert.False(PaymentValidations.IsOutsideEu(Session("")));
        Assert.False(PaymentValidations.IsOutsideEu(null!));
    }
}
