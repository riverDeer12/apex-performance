using ApexPerformance.API.Database.Entities.Abstract;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Prepared training and/or nutrition plan sold online to Membership clients.
/// </summary>
public class MembershipProduct : BaseEntity
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    public decimal Price { get; set; }

    public bool IncludesTrainingPlan { get; set; }
    public bool IncludesNutritionPlan { get; set; }

    // How long the plan lasts, empty when it isn't limited.
    public int? DurationWeeks { get; set; }

    // Only active products are offered for sale.
    public bool IsActive { get; set; }
}
