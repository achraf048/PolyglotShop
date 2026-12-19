using PolyglotShop.ViewModels;

namespace PolyglotShop.Services.Interfaces;

public interface IRecommendationService
{
    Task<List<RecommendedProductViewModel>> GetRecommendationsForProductAsync(
        string productId,
        string? currentUserId,
        int limit = 4,
        CancellationToken ct = default);
}
