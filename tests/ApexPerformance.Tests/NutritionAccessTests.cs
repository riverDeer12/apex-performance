using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Ingredients;
using ApexPerformance.API.Features.MeasurementUnits;
using ApexPerformance.API.Features.Recipes;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Ingredients, measurement units and recipes are changed by the staff only.
/// </summary>
public class NutritionAccessTests
{
    private static readonly string[] Staff = [UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach];

    private static readonly ApexPerformanceContext NoContext = null!;

    // Creating endpoints reads FastEndpoints' services through its resolver.
    public NutritionAccessTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private static BaseEndpoint Create(string name)
    {
        // Factory.Create runs Configure(); the dependencies are not used by it.
        var ingredients = RecordingProxy<IIngredientService>.Create().Fake;
        var recipes = RecordingProxy<IRecipeService>.Create().Fake;

        return name switch
        {
            "create ingredient" => Factory.Create<CreateIngredientEndpoint>(NoContext, ingredients),
            "update ingredient" => Factory.Create<UpdateIngredientEndpoint>(NoContext, ingredients),
            "create measurement unit" => Factory.Create<CreateMeasurementUnitEndpoint>(NoContext),
            "update measurement unit" => Factory.Create<UpdateMeasurementUnitEndpoint>(NoContext),
            "create recipe" => Factory.Create<CreateRecipeEndpoint>(NoContext, recipes),
            "update recipe" => Factory.Create<UpdateRecipeEndpoint>(NoContext, recipes),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    [Theory]
    [InlineData("create ingredient")]
    [InlineData("update ingredient")]
    [InlineData("create measurement unit")]
    [InlineData("update measurement unit")]
    [InlineData("create recipe")]
    [InlineData("update recipe")]
    public void Changing_nutrition_data_is_for_staff_only(string name)
    {
        var endpoint = Create(name);

        Assert.False(endpoint.Definition.AnonymousVerbs?.Length > 0, name);
        Assert.Equal(Staff.Order(), endpoint.Definition.AllowedRoles!.Order());
        Assert.DoesNotContain(UserRoles.Client, endpoint.Definition.AllowedRoles!);
    }
}
