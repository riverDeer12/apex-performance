using ApexPerformance.API.Features.Shop;

namespace ApexPerformance.Tests;

public class ShopValidationTests
{
    private static ShopContactRequest Contact(string message)
        => new("Ana", "ana@example.com", message, null, null);

    [Theory]
    [InlineData("Bok")]
    [InlineData("  ab  ")]
    public void Contact_message_needs_at_least_five_characters_like_the_shop_form(string message)
    {
        Assert.False(new ShopContactValidator().Validate(Contact(message)).IsValid);
    }

    [Fact]
    public void Contact_message_of_five_characters_is_enough()
    {
        Assert.True(new ShopContactValidator().Validate(Contact("Hvala")).IsValid);
    }
}
