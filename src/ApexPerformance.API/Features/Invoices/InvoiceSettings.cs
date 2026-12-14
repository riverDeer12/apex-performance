namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Seller data and number parts printed on invoices, from the "Invoices" configuration
/// section. Defaults are the business data used in shop e-mails; IBAN has no default.
/// </summary>
public record InvoiceSettings(
    string SellerName,
    string SellerAddress,
    string SellerOib,
    string? Iban,
    string BusinessPremise,
    string Device,
    int DueDays)
{
    // Apex Performance isn't in the VAT system, the law requires this note on its invoices.
    public const string VatNote = "Porezni obveznik nije u sustavu PDV-a (čl. 90. st. 2. Zakona o PDV-u).";

    public const string ProFormaNote =
        "Ovo je predračun i nije fiskalizirani račun. Fiskalizirani račun izdaje se nakon uplate.";

    public static InvoiceSettings From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Invoices");

        return new InvoiceSettings(
            Value(section["SellerName"]) ?? "Apex Performance, obrt za usluge, vl. Gabriel Mihelčić",
            Value(section["SellerAddress"]) ?? "Trtni 21, Mladenići, Viškovo",
            Value(section["SellerOib"]) ?? "81729432712",
            Value(section["Iban"]),
            // Fiscalized invoices (issued outside the app) use premise 1 and device 1, so pro forma
            // numbers take their own premise mark to never look like a fiscalized invoice number.
            Value(section["BusinessPremise"]) ?? "PP1",
            Value(section["Device"]) ?? "1",
            int.TryParse(section["DueDays"], out var dueDays) && dueDays > 0 ? dueDays : 8);
    }

    private static string? Value(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
