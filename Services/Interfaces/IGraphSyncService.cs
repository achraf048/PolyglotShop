using PolyglotShop.Models.Graph;
using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Services.Interfaces;

public interface IGraphSyncService
{
    Task EnsureConstraintsAsync(CancellationToken ct = default);
    Task SyncUserAsync(User user, CancellationToken ct = default);
    Task DeleteUserAsync(string userId, CancellationToken ct = default);
    Task SyncCategoryAsync(Category category, CancellationToken ct = default);
    Task DeleteCategoryAsync(string categoryId, CancellationToken ct = default);
    Task SyncProductAsync(Product product, Category? category = null, CancellationToken ct = default);
    Task DeleteProductAsync(string productId, CancellationToken ct = default);
    Task RecordProductViewAsync(User user, Product product, CancellationToken ct = default);
    Task SyncOrderToGraphAsync(Order order, User? user = null, CancellationToken ct = default);
    Task FullSyncFromMongoAsync(bool resetOrderDerivedEdges = true, CancellationToken ct = default);
    Task<GraphStats> GetGraphStatsAsync(CancellationToken ct = default);
}
