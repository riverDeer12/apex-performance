using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.MembershipProducts;

public record MembershipProductResponse(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    bool IncludesTrainingPlan,
    bool IncludesNutritionPlan,
    int? DurationWeeks,
    bool IsActive)
{
    public static MembershipProductResponse From(MembershipProduct product) => new(
        product.Id, product.Name, product.Description, product.Price, product.IncludesTrainingPlan,
        product.IncludesNutritionPlan, product.DurationWeeks, product.IsActive);
}

public record SaveMembershipProductRequest(
    string Name,
    string? Description,
    decimal Price,
    bool IncludesTrainingPlan,
    bool IncludesNutritionPlan,
    int? DurationWeeks,
    bool IsActive);

/// <summary>
/// All Membership products, for the staff (coaches pick them on invoices).
/// </summary>
public class GetMembershipProductsEndpoint : EndpointWithoutRequest<List<MembershipProductResponse>>
{
    private readonly ApexPerformanceContext _context;

    public GetMembershipProductsEndpoint(ApexPerformanceContext context) => _context = context;

    public override void Configure()
    {
        Get("api/membership-products");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("MembershipProducts"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var products = await _context.MembershipProducts
            .OrderByDescending(x => x.IsActive).ThenBy(x => x.Name)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        await SendAsync(products.Select(MembershipProductResponse.From).ToList(), cancellation: cancellationToken);
    }
}

/// <summary>
/// Active Membership products offered online, for anyone.
/// </summary>
public class GetPublicMembershipProductsEndpoint : EndpointWithoutRequest<List<MembershipProductResponse>>
{
    private readonly ApexPerformanceContext _context;

    public GetPublicMembershipProductsEndpoint(ApexPerformanceContext context) => _context = context;

    public override void Configure()
    {
        Get("api/membership-products/public");
        AllowAnonymous();
        Options(x => x.WithTags("MembershipProducts"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var products = await _context.MembershipProducts
            .Where(x => x.IsActive)
            .OrderBy(x => x.Price).ThenBy(x => x.Name)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        await SendAsync(products.Select(MembershipProductResponse.From).ToList(), cancellation: cancellationToken);
    }
}

/// <summary>
/// Administrators add Membership products.
/// </summary>
public class CreateMembershipProductEndpoint : Endpoint<SaveMembershipProductRequest, MembershipProductResponse>
{
    private readonly ApexPerformanceContext _context;

    public CreateMembershipProductEndpoint(ApexPerformanceContext context) => _context = context;

    public override void Configure()
    {
        Post("api/membership-products");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator);
        Options(x => x.WithTags("MembershipProducts"));
    }

    public override async Task HandleAsync(SaveMembershipProductRequest request, CancellationToken cancellationToken)
    {
        var product = new MembershipProduct { Name = "" };
        MembershipProductFields.Apply(product, request);

        _context.MembershipProducts.Add(product);
        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(MembershipProductResponse.From(product), cancellation: cancellationToken);
    }
}

/// <summary>
/// Administrators change Membership products; invoices keep the name and price they were made with.
/// </summary>
public class UpdateMembershipProductEndpoint : Endpoint<SaveMembershipProductRequest, MembershipProductResponse>
{
    private readonly ApexPerformanceContext _context;

    public UpdateMembershipProductEndpoint(ApexPerformanceContext context) => _context = context;

    public override void Configure()
    {
        Put("api/membership-products/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator);
        Options(x => x.WithTags("MembershipProducts"));
    }

    public override async Task HandleAsync(SaveMembershipProductRequest request, CancellationToken cancellationToken)
    {
        var id = Route<Guid>("id", isRequired: true);

        var product = await _context.MembershipProducts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (product is null)
            ThrowError(ErrorCodes.NotFound);

        MembershipProductFields.Apply(product, request);
        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(MembershipProductResponse.From(product), cancellation: cancellationToken);
    }
}

internal static class MembershipProductFields
{
    public static void Apply(MembershipProduct product, SaveMembershipProductRequest request)
    {
        product.Name = request.Name.Trim();
        product.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        product.Price = request.Price;
        product.IncludesTrainingPlan = request.IncludesTrainingPlan;
        product.IncludesNutritionPlan = request.IncludesNutritionPlan;
        product.DurationWeeks = request.DurationWeeks;
        product.IsActive = request.IsActive;
    }
}

public sealed class SaveMembershipProductValidator : Validator<SaveMembershipProductRequest>
{
    public SaveMembershipProductValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Name).MaximumLength(200).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Description).MaximumLength(2000).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Price).InclusiveBetween(0, 100_000).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.DurationWeeks).InclusiveBetween(1, 520).WithMessage(ErrorCodes.NotValid);
        // A product without a training or a nutrition plan has nothing to sell.
        RuleFor(x => x).Must(x => x.IncludesTrainingPlan || x.IncludesNutritionPlan)
            .WithName(nameof(SaveMembershipProductRequest.IncludesTrainingPlan)).WithMessage(ErrorCodes.Required);
    }
}
