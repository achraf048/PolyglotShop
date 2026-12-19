using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Services.Interfaces;

public record CartOperationResult(bool Succeeded, string Message, Cart? Cart = null);

public interface ICartService
{
    Task<Cart> GetCartAsync(string userId, CancellationToken ct = default);
    Task<int> GetCartItemCountAsync(string userId, CancellationToken ct = default);
    Task<CartOperationResult> AddItemAsync(string userId, string productId, int quantity = 1, CancellationToken ct = default);
    Task<CartOperationResult> UpdateQuantityAsync(string userId, string productId, int quantity, CancellationToken ct = default);
    Task<CartOperationResult> RemoveItemAsync(string userId, string productId, CancellationToken ct = default);
    Task<CartOperationResult> ClearCartAsync(string userId, CancellationToken ct = default);
}
