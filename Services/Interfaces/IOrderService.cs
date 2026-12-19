using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Services.Interfaces;

public record CheckoutResult(bool Succeeded, Order? Order, string Message);

public interface IOrderService
{
    Task<CheckoutResult> CheckoutAsync(string userId, CancellationToken ct = default);
    Task<bool> UpdateOrderStatusAsync(string orderId, string newStatus, CancellationToken ct = default);
    Task<bool> CancelOrderAsync(string orderId, string actingUserId, bool isAdmin, CancellationToken ct = default);
}
