using ApexPerformance.API.Database.Entities.Abstract;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Product of the webshop (shop.apex-performance.fit). What is bought is
/// one of its variants (size and color), each with its own stock.
/// </summary>
public class ShopProduct : BaseEntity
{
    public required string Name { get; set; }

    // Part of the product's address in the shop, e.g. "majica-apex-crna".
    public required string Slug { get; set; }

    public required string Description { get; set; }

    // Free text the shop groups products by, e.g. "Majice".
    public required string Category { get; set; }

    // ShopGenders value; null for products that are for everyone (accessories).
    public string? Gender { get; set; }

    public decimal Price { get; set; }

    // Daily price list (ShopPriceListService): product code, barcode and brand of the row,
    // and the anchor price, the price on the anchor date ("bazna cijena"), shown next to the price.
    public string? Code { get; set; }
    public string? Barcode { get; set; }
    public string? Brand { get; set; }
    public decimal? AnchorPrice { get; set; }

    // Only active products are shown in the shop.
    public bool IsActive { get; set; }

    public int SortOrder { get; set; }

    // Words customers filter and search by, e.g. "trening", "pamuk", "ljeto".
    public List<string> Keywords { get; set; } = [];

    // Products picked in the administration that go with this one, in the shown order;
    // the shop fills up the rest of its suggestions itself.
    public List<Guid> RelatedProductIds { get; set; } = [];

    public ICollection<ShopProductVariant> Variants { get; set; } = new List<ShopProductVariant>();

    public ICollection<ShopProductImage> Images { get; set; } = new List<ShopProductImage>();
}
