using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Repositories.Interfaces;

public interface IProductRepository
{
    Task<List<Product>> GetAllAsync(bool activeOnly = false, CancellationToken ct = default);
    Task<List<Product>> SearchAsync(string? query, string? categoryId, bool activeOnly = true, CancellationToken ct = default);
    Task<(List<Product> Items, long TotalCount)> SearchPagedAsync(
        string? query,
        string? categoryId,
        int page = 1,
        int pageSize = 12,
        bool activeOnly = true,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        string? sortBy = null,
        bool inStockOnly = false,
        CancellationToken ct = default);
    Task<Product?> GetByIdAsync(string id, CancellationToken ct = default);
    Task<List<Product>> GetByIdsAsync(IEnumerable<string> ids, bool activeOnly = true, CancellationToken ct = default);
    Task<List<Product>> GetByCategoryAsync(string categoryId, string? excludeProductId = null, int limit = 4, CancellationToken ct = default);
    Task<Product> CreateAsync(Product product, CancellationToken ct = default);
    Task UpdateAsync(Product product, CancellationToken ct = default);
    Task<bool> TryDecrementStockAsync(string productId, int quantity, CancellationToken ct = default);
    Task IncrementStockAsync(string productId, int quantity, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
    Task<long> CountAsync(CancellationToken ct = default);
}
