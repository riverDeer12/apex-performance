using System.Text.Json.Nodes;
using ApexPerformance.API.Middlewares;

namespace ApexPerformance.Tests;

public class RequestLogRedactionTests
{
    [Fact]
    public void Passwords_tokens_and_secrets_are_hidden()
    {
        var logged = AdditionalRequestLogging.Redact(
            """{"username":"ana@example.com","password":"Lozinka1!","newPassword":"x","fcmToken":"abc","clientSecret":"s"}""");

        var json = JsonNode.Parse(logged)!.AsObject();

        Assert.Equal("ana@example.com", (string?)json["username"]);
        Assert.Equal("***", (string?)json["password"]);
        Assert.Equal("***", (string?)json["newPassword"]);
        Assert.Equal("***", (string?)json["fcmToken"]);
        Assert.Equal("***", (string?)json["clientSecret"]);
        Assert.DoesNotContain("Lozinka1!", logged);
    }

    [Fact]
    public void Names_are_matched_without_case()
    {
        var logged = AdditionalRequestLogging.Redact("""{"PASSWORD":"a","Token":"b"}""");

        Assert.DoesNotContain("\"a\"", logged);
        Assert.DoesNotContain("\"b\"", logged);
    }

    [Fact]
    public void Nested_objects_and_arrays_are_hidden_too()
    {
        var logged = AdditionalRequestLogging.Redact(
            """{"user":{"password":"tajna1"},"devices":[{"token":"tajna2","name":"iPhone"}]}""");

        Assert.DoesNotContain("tajna1", logged);
        Assert.DoesNotContain("tajna2", logged);
        Assert.Contains("iPhone", logged);
    }

    [Fact]
    public void Text_that_is_not_json_is_logged_as_it_is()
    {
        Assert.Equal("hello", AdditionalRequestLogging.Redact("hello"));
        Assert.Equal("", AdditionalRequestLogging.Redact(""));
    }

    [Fact]
    public void Long_bodies_are_cut()
    {
        var logged = AdditionalRequestLogging.Redact(new string('a', 5000));

        Assert.Equal(4001, logged.Length);
        Assert.EndsWith("…", logged);
    }
}
