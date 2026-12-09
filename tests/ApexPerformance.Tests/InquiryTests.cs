using ApexPerformance.API.Features.Inquiries;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApexPerformance.Tests;

public class InquiryTests
{
    private static SendInquiryRequest Request(string program = InquiryPrograms.PrivateCoaching,
        string name = "Ana Horvat", string email = "ana@example.com", string? phone = "+385 91 123 4567",
        string message = "Želim početi trenirati.", string? website = null)
        => new(program, name, email, phone, message, website);

    private static (SendInquiryEndpoint Endpoint, RecordingProxy<IEmailService> Mail) Endpoint(
        Dictionary<string, string?>? settings = null)
    {
        var (email, recorder) = RecordingProxy<IEmailService>.Create();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build();

        var endpoint = Factory.Create<SendInquiryEndpoint>(email, configuration,
            NullLogger<SendInquiryEndpoint>.Instance);

        return (endpoint, recorder);
    }

    // Validation ---------------------------------------------------------------------

    [Fact]
    public void Valid_inquiry_passes_validation()
    {
        Assert.True(new SendInquiryValidator().Validate(Request()).IsValid);
        Assert.True(new SendInquiryValidator().Validate(Request(InquiryPrograms.OnlineCoaching, phone: null)).IsValid);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("")]
    [InlineData("privatecoaching")]
    public void Unknown_program_is_rejected(string program)
    {
        var result = new SendInquiryValidator().Validate(Request(program));

        Assert.Contains(result.Errors, x => x.PropertyName == nameof(SendInquiryRequest.Program));
    }

    [Fact]
    public void Name_email_and_message_are_required()
    {
        var result = new SendInquiryValidator().Validate(Request(name: "", email: "", message: ""));

        Assert.Contains(result.Errors, x => x.PropertyName == nameof(SendInquiryRequest.Name));
        Assert.Contains(result.Errors, x => x.PropertyName == nameof(SendInquiryRequest.Email));
        Assert.Contains(result.Errors, x => x.PropertyName == nameof(SendInquiryRequest.Message));
    }

    [Fact]
    public void Invalid_email_and_too_long_fields_are_rejected()
    {
        Assert.False(new SendInquiryValidator().Validate(Request(email: "ana-at-example.com")).IsValid);
        Assert.False(new SendInquiryValidator().Validate(Request(name: new string('a', 101))).IsValid);
        Assert.False(new SendInquiryValidator().Validate(Request(phone: new string('1', 41))).IsValid);
        Assert.False(new SendInquiryValidator().Validate(Request(message: new string('a', 4001))).IsValid);
        Assert.True(new SendInquiryValidator().Validate(Request(message: new string('a', 4000))).IsValid);
    }

    [Fact]
    public void Program_names_are_shown_in_english()
    {
        Assert.Equal("Online coaching", InquiryPrograms.Name(InquiryPrograms.OnlineCoaching));
        Assert.Equal("Private coaching", InquiryPrograms.Name(InquiryPrograms.PrivateCoaching));
    }

    // Endpoint -----------------------------------------------------------------------

    [Fact]
    public async Task Inquiry_goes_to_the_studio_trimmed()
    {
        var (endpoint, mail) = Endpoint();

        await endpoint.HandleAsync(Request(name: "  Ana Horvat ", email: " ana@example.com ", phone: "  "),
            CancellationToken.None);

        var call = Assert.Single(mail.Calls);
        Assert.Equal(nameof(IEmailService.SendInquiryEmail), call.Method);
        Assert.Equal(SendInquiryEndpoint.DefaultEmail, call.Arguments[0]);
        Assert.Equal("Private coaching", call.Arguments[1]);
        Assert.Equal("Ana Horvat", call.Arguments[2]);
        Assert.Equal("ana@example.com", call.Arguments[3]);
        // An empty phone is sent as none.
        Assert.Null(call.Arguments[4]);
        Assert.Equal(StatusCodes.Status204NoContent, endpoint.HttpContext.Response.StatusCode);
    }

    [Fact]
    public async Task Studio_address_comes_from_the_settings_when_set()
    {
        var (endpoint, mail) = Endpoint(new() { ["Inquiries:Email"] = "info@example.com" });

        await endpoint.HandleAsync(Request(), CancellationToken.None);

        Assert.Equal("info@example.com", Assert.Single(mail.Calls).Arguments[0]);
    }

    [Fact]
    public async Task Filled_hidden_field_looks_sent_but_sends_nothing()
    {
        var (endpoint, mail) = Endpoint();

        await endpoint.HandleAsync(Request(website: "http://spam.example"), CancellationToken.None);

        Assert.Empty(mail.Calls);
        Assert.Equal(StatusCodes.Status204NoContent, endpoint.HttpContext.Response.StatusCode);
    }

    [Fact]
    public async Task Failed_email_is_reported_as_not_sent()
    {
        var (endpoint, mail) = Endpoint();
        mail.Throw = new InvalidOperationException("SMTP down");

        await endpoint.HandleAsync(Request(), CancellationToken.None);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, endpoint.HttpContext.Response.StatusCode);
    }
}
