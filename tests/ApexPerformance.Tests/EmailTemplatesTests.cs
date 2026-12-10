using System.Text.RegularExpressions;

namespace ApexPerformance.Tests;

/// <summary>
/// The HTML email templates are copied next to the API (Templates/*.html) and filled in
/// by EmailService with {{Placeholder}} replacements.
/// </summary>
public partial class EmailTemplatesTests
{
    private static string TemplatesFolder => Path.Combine(AppContext.BaseDirectory, "Templates");

    private static string Template(string name) => File.ReadAllText(Path.Combine(TemplatesFolder, name));

    private static IEnumerable<string> Placeholders(string html)
        => Placeholder().Matches(html).Select(x => x.Groups[1].Value).Distinct().Order();

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();

    public static TheoryData<string> AllTemplates()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Templates"), "*.html"))
            data.Add(Path.GetFileName(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(AllTemplates))]
    public void Templates_are_complete_html(string name)
    {
        var html = Template(name);

        Assert.StartsWith("<!DOCTYPE html>", html.TrimStart('﻿').TrimStart(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("</html>", html);
        Assert.Contains("charset=\"UTF-8\"", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inquiry_template_has_the_fields_the_code_fills_in()
    {
        Assert.Equal(new[] { "Email", "Message", "Name", "Phone", "Program" },
            Placeholders(Template("InquiryEmail.html")));
    }

    [Fact]
    public void New_registration_template_has_the_fields_the_code_fills_in()
    {
        Assert.Equal(new[] { "ClientsLink", "Email", "Name", "Phone" },
            Placeholders(Template("NewRegistrationEmail.html")));
    }

    [Fact]
    public void Welcome_email_has_the_fields_the_code_fills_in_and_says_ti()
    {
        var html = Template("CredentialsEmail.html");

        Assert.Equal(new[] { "ForgotPasswordLink", "LinkValidHours", "SetPasswordLink", "Username" },
            Placeholders(html));
        // Clients are addressed informally in Croatian.
        Assert.Contains("postavi svoju lozinku", html);
        Assert.DoesNotMatch(@"\b(Vaš[aeu]?|vas|vam|postavite|kopirajte|možete|Dobrodošli)\b", html);
    }

    [Fact]
    public void Placeholders_are_not_inside_the_styles()
    {
        // A {{...}} in <style> would be replaced with user text inside CSS.
        foreach (var file in Directory.GetFiles(TemplatesFolder, "*.html"))
        {
            var html = File.ReadAllText(file);
            foreach (Match style in Regex.Matches(html, "<style>(.*?)</style>", RegexOptions.Singleline))
                Assert.DoesNotMatch(Placeholder(), style.Groups[1].Value);
        }
    }
}
