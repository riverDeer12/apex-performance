using ApexPerformance.API.Features.Users;

namespace ApexPerformance.Tests;

public class RegistrationTests
{
    private static RegisterUserRequest Request(string firstName = "Ana", string lastName = "Horvat",
        string email = "ana@example.com", string phone = "+385911234567")
        => new(firstName, lastName, email, phone);

    [Fact]
    public void Valid_registration_passes_validation()
    {
        Assert.True(new RegisterUserValidator().Validate(Request()).IsValid);
    }

    [Fact]
    public void All_fields_are_required()
    {
        var result = new RegisterUserValidator().Validate(Request("", "", "", ""));

        Assert.Equal(
            new[] { "Email", "FirstName", "LastName", "Phone" },
            result.Errors.Select(x => x.PropertyName).Distinct().Order());
    }

    [Theory]
    [InlineData("ana")]
    [InlineData("ana@")]
    [InlineData("@example.com")]
    public void Invalid_email_is_rejected(string email)
    {
        Assert.False(new RegisterUserValidator().Validate(Request(email: email)).IsValid);
    }

    [Fact]
    public void Too_long_fields_are_rejected()
    {
        Assert.False(new RegisterUserValidator().Validate(Request(firstName: new string('a', 101))).IsValid);
        Assert.False(new RegisterUserValidator().Validate(Request(lastName: new string('a', 101))).IsValid);
        Assert.False(new RegisterUserValidator().Validate(Request(phone: new string('1', 31))).IsValid);
        Assert.False(new RegisterUserValidator()
            .Validate(Request(email: new string('a', 250) + "@example.com")).IsValid);
    }

    [Fact]
    public void Hidden_field_is_not_validated()
    {
        // Bots fill it in; the endpoint ignores such a registration instead of rejecting it.
        Assert.True(new RegisterUserValidator().Validate(Request() with { Website = "http://spam.example" }).IsValid);
    }
}
