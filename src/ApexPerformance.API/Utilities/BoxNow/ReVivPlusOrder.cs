namespace ApexPerformance.API.Utilities.BoxNow;

/// <summary>
/// When the ReViv Plus success page (GET api/shipping-providers/box-now/reviv-plus/create-order/{sessionId})
/// may create the BoxNow parcel. The page is open to anyone with the Stripe session id, and the buyer
/// can open it again, so the parcel is made only for a paid checkout and only once: its id is kept in
/// the payment's metadata on Stripe, and a later visit only shows the order. Before, every visit made
/// a new parcel and emailed a new label, also for a checkout that was not paid.
/// </summary>
public static class ReVivPlusOrder
{
    /// <summary>Key of the BoxNow parcel id in the Stripe PaymentIntent's metadata.</summary>
    public const string ParcelMetadataKey = "BoxNowParcelId";

    /// <summary>Whether the Stripe checkout is complete and the money is in.</summary>
    public static bool IsPaid(string? sessionStatus, string? paymentStatus) =>
        sessionStatus == "complete" && paymentStatus == "paid";

    /// <summary>Whether a parcel was already made for this payment.</summary>
    public static bool HasParcel(IReadOnlyDictionary<string, string>? paymentIntentMetadata) =>
        paymentIntentMetadata is not null &&
        paymentIntentMetadata.TryGetValue(ParcelMetadataKey, out var parcelId) &&
        !string.IsNullOrWhiteSpace(parcelId);
}
