using PolyglotShop.Models.Mongo;

namespace PolyglotShop.ViewModels;

public class CatalogViewModel
{
    public string? SearchQuery { get; set; }
    public string? SelectedCategoryId { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public string SortBy { get; set; } = "name";
    public bool InStockOnly { get; set; }

    public List<Category> Categories { get; set; } = new();
    public List<ProductCardViewModel> Products { get; set; } = new();

    public int CurrentPage { get; set; } = 1;
    public int PageSize { get; set; } = 12;
    public long TotalCount { get; set; }
    public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPreviousPage => CurrentPage > 1;
    public bool HasNextPage => CurrentPage < TotalPages;
}

public class ProductCardViewModel
{
    public Product Product { get; set; } = new();
    public string CategoryName { get; set; } = "Uncategorized";
}

public class ProductDetailsViewModel
{
    public Product Product { get; set; } = new();
    public string CategoryName { get; set; } = "Uncategorized";
    public List<RecommendedProductViewModel> Recommendations { get; set; } = new();
}

public class RecommendedProductViewModel
{
    public Product Product { get; set; } = new();
    public string CategoryName { get; set; } = "Uncategorized";
    public string Reason { get; set; } = string.Empty;
    public long Score { get; set; }
    public string Source { get; set; } = "Neo4j";
}
