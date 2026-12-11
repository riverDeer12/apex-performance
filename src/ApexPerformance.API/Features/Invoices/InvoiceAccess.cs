using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Administrators see all invoices, coaches only invoices of their own clients
/// (not ones without a client, e.g. online Membership purchases).
/// </summary>
public static class InvoiceAccess
{
    public static async Task<IQueryable<Invoice>> GetVisibleInvoices(ApexPerformanceContext context,
        ICurrentUserService currentUserService, CancellationToken cancellationToken)
    {
        if (TrainingAccess.IsAdministrator(currentUserService))
            return context.Invoices;

        if (!currentUserService.LoggedUserHasRole(UserRoles.Coach))
            return context.Invoices.Where(_ => false);

        var clientIds = await context.CoachClients
            .Where(x => x.Coach.UserId == currentUserService.UserId)
            .Select(x => x.ClientId)
            .ToListAsync(cancellationToken);

        return context.Invoices.Where(x => x.ClientId != null && clientIds.Contains(x.ClientId.Value));
    }

    public static async Task<Invoice?> FindVisible(ApexPerformanceContext context,
        ICurrentUserService currentUserService, Guid id, CancellationToken cancellationToken)
    {
        var invoices = await GetVisibleInvoices(context, currentUserService, cancellationToken);

        return await invoices
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }
}
