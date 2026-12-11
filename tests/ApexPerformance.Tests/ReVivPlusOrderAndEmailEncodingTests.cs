using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Utilities.BoxNow;

namespace ApexPerformance.Tests;

/// <summary>
/// The ReViv Plus success page makes a BoxNow parcel only for a paid checkout and only once;
/// names typed in by clients reach HTML emails encoded.
/// </summary>
public class ReVivPlusOrderAndEmailEncodingTests
{
    [Fact]
    public void Parcel_only_for_a_complete_and_paid_checkout()
    {
        Assert.True(ReVivPlusOrder.IsPaid("complete", "paid"));

        Assert.False(ReVivPlusOrder.IsPaid("open", "unpaid"));
        Assert.False(ReVivPlusOrder.IsPaid("expired", "unpaid"));
        // Delayed payment methods: the checkout is complete but the money is not in yet.
        Assert.False(ReVivPlusOrder.IsPaid("complete", "unpaid"));
        Assert.False(ReVivPlusOrder.IsPaid(null, null));
    }

    [Fact]
    public void Second_visit_of_the_success_page_makes_no_new_parcel()
    {
        Assert.False(ReVivPlusOrder.HasParcel(null));
        Assert.False(ReVivPlusOrder.HasParcel(new Dictionary<string, string> { ["BoxNowLockerId"] = "4" }));
        Assert.False(ReVivPlusOrder.HasParcel(new Dictionary<string, string> { [ReVivPlusOrder.ParcelMetadataKey] = " " }));

        Assert.True(ReVivPlusOrder.HasParcel(new Dictionary<string, string>
        {
            ["BoxNowLockerId"] = "4",
            [ReVivPlusOrder.ParcelMetadataKey] = "9212345678"
        }));
    }

    [Fact]
    public void Names_in_emails_are_encoded()
    {
        Assert.Equal("&lt;a href=&quot;https://evil.example&quot;&gt;Ana&lt;/a&gt;",
            EmailService.Html("<a href=\"https://evil.example\">Ana</a>"));
        Assert.Equal("Ana Horvat", EmailService.Html("Ana Horvat"));
        Assert.Equal("Đurđa Šimić", EmailService.Html("Đurđa Šimić"));
        Assert.Equal(string.Empty, EmailService.Html(null));
    }
}
