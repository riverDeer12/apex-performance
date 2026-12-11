using System.Globalization;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Pro forma invoice as an A4 PDF, in Croatian.
/// </summary>
public static class InvoicePdf
{
    private static readonly CultureInfo Croatian = CultureInfo.GetCultureInfo("hr-HR");
    private const string Blue = "#1f4fd8";

    static InvoicePdf()
    {
        // Apex Performance is a small business, under the Community license's revenue limit.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static string FileName(Invoice invoice) => $"predracun-{invoice.Number.Replace('/', '-')}.pdf";

    public static string PlanName(string plan) => plan switch
    {
        ClientPlans.PrivateCoaching => "Private Coaching",
        ClientPlans.OnlineCoaching => "Online Coaching",
        ClientPlans.Membership => "Membership",
        _ => plan
    };

    public static string Money(decimal amount) => amount.ToString("N2", Croatian) + " EUR";

    public static string Date(DateTimeOffset moment)
        => InvoiceNumbering.InZagreb(moment).ToString("dd.MM.yyyy.", Croatian);

    private static string Number(decimal value) => value.ToString("0.##", Croatian);

    public static byte[] Generate(Invoice invoice, InvoiceSettings settings)
    {
        var items = invoice.Items.OrderBy(x => x.Position).ToList();

        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(x => x.FontSize(10).FontColor("#1b1f29"));

            page.Header().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(seller =>
                    {
                        seller.Item().Text(settings.SellerName).Bold().FontSize(12);
                        seller.Item().Text(settings.SellerAddress);
                        seller.Item().Text("OIB: " + settings.SellerOib);
                        if (settings.Iban is not null)
                            seller.Item().Text("IBAN: " + settings.Iban);
                    });

                    row.ConstantItem(200).AlignRight().Column(title =>
                    {
                        title.Item().AlignRight().Text("PREDRAČUN").Bold().FontSize(18).FontColor(Blue);
                        title.Item().AlignRight().Text("Broj: " + invoice.Number).Bold();
                        title.Item().AlignRight().Text("Datum izdavanja: " + Date(invoice.IssuedAt));
                        title.Item().AlignRight().Text("Rok plaćanja: " + Date(invoice.DueDate));
                    });
                });

                column.Item().PaddingTop(10).LineHorizontal(2).LineColor(Blue);
            });

            page.Content().PaddingTop(20).Column(column =>
            {
                column.Spacing(14);

                column.Item().Column(buyer =>
                {
                    buyer.Item().Text("Kupac").FontColor("#5b6475");
                    buyer.Item().Text(invoice.CustomerName).Bold();
                    if (invoice.CustomerAddress is not null)
                        buyer.Item().Text(invoice.CustomerAddress);
                    buyer.Item().Text(invoice.CustomerEmail);
                    buyer.Item().PaddingTop(4).Text("Usluga: " + PlanName(invoice.Plan));
                });

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(24);
                        columns.RelativeColumn();
                        columns.ConstantColumn(55);
                        columns.ConstantColumn(85);
                        columns.ConstantColumn(85);
                    });

                    table.Header(header =>
                    {
                        foreach (var (text, right) in new[]
                                 {
                                     ("#", false), ("Opis", false), ("Kol.", true), ("Cijena", true), ("Iznos", true)
                                 })
                        {
                            var cell = header.Cell().Background("#eef2fb").Padding(5);
                            (right ? cell.AlignRight() : cell).Text(text).Bold();
                        }
                    });

                    for (var i = 0; i < items.Count; i++)
                    {
                        var item = items[i];

                        table.Cell().BorderBottom(1).BorderColor("#e3e7ef").Padding(5).Text((i + 1) + ".");
                        table.Cell().BorderBottom(1).BorderColor("#e3e7ef").Padding(5).Text(item.Description);
                        table.Cell().BorderBottom(1).BorderColor("#e3e7ef").Padding(5).AlignRight()
                            .Text(Number(item.Quantity));
                        table.Cell().BorderBottom(1).BorderColor("#e3e7ef").Padding(5).AlignRight()
                            .Text(Money(item.UnitPrice));
                        table.Cell().BorderBottom(1).BorderColor("#e3e7ef").Padding(5).AlignRight()
                            .Text(Money(item.Amount));
                    }
                });

                column.Item().AlignRight().Text(text =>
                {
                    text.Span("Ukupno za platiti: ").Bold().FontSize(12);
                    text.Span(Money(invoice.Total)).Bold().FontSize(12).FontColor(Blue);
                });

                column.Item().Column(payment =>
                {
                    payment.Item().Text("Podaci za plaćanje").Bold();
                    payment.Item().Text("Primatelj: " + settings.SellerName);
                    if (settings.Iban is not null)
                        payment.Item().Text("IBAN: " + settings.Iban);
                    payment.Item().Text("Model i poziv na broj: HR00 " +
                                        InvoiceNumbering.PaymentReference(invoice.SequenceNumber, invoice.Year));
                    payment.Item().Text("Opis plaćanja: Predračun " + invoice.Number);
                });

                if (invoice.Note is not null)
                    column.Item().Text("Napomena: " + invoice.Note);

                if (invoice.CanceledAt is not null)
                    column.Item().Text("STORNIRANO " + Date(invoice.CanceledAt.Value)).Bold().FontColor("#c62828");
            });

            page.Footer().Column(footer =>
            {
                footer.Item().LineHorizontal(1).LineColor("#e3e7ef");
                footer.Item().PaddingTop(6).Text(InvoiceSettings.VatNote).FontSize(8).FontColor("#5b6475");
                footer.Item().Text(InvoiceSettings.ProFormaNote).FontSize(8).FontColor("#5b6475");
            });
        })).GeneratePdf();
    }
}
