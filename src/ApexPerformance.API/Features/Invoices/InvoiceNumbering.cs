using ApexPerformance.API.Database;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Invoice numbers in the Croatian form "sequence/business premise/device",
/// the sequence starts from 1 every year (by the Croatian calendar).
/// </summary>
public static class InvoiceNumbering
{
    private static readonly TimeZoneInfo Zagreb = FindZagreb();

    public static DateTimeOffset InZagreb(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zagreb);

    public static int YearOf(DateTimeOffset moment) => InZagreb(moment).Year;

    public static string Format(int sequenceNumber, InvoiceSettings settings)
        => $"{sequenceNumber}/{settings.BusinessPremise}/{settings.Device}";

    // Payment reference for model HR00, e.g. "12-2026".
    public static string PaymentReference(int sequenceNumber, int year) => $"{sequenceNumber}-{year}";

    public static async Task<int> NextSequenceNumber(ApexPerformanceContext context, int year,
        CancellationToken cancellationToken)
    {
        var last = await context.Invoices
            .IgnoreQueryFilters()
            .Where(x => x.Year == year)
            .MaxAsync(x => (int?)x.SequenceNumber, cancellationToken);

        return (last ?? 0) + 1;
    }

    private static TimeZoneInfo FindZagreb()
    {
        foreach (var id in new[] { "Europe/Zagreb", "Central European Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }
}
