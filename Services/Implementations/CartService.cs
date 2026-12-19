using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;

namespace PolyglotShop.Services.Implementations;

public class CartService : ICartService
{
    private readonly ICartRepository _cartRepository;
    private readonly IProductRepository _productRepository;

    public CartService(ICartRepository cartRepository, IProductRepository productRepository)
    {
        _cartRepository = cartRepository;
        _productRepository = productRepository;
    }

    public Task<Cart> GetCartAsync(string userId, CancellationToken ct = default) =>
        _cartRepository.GetOrCreateByUserIdAsync(userId, ct);

    public async Task<int> GetCartItemCountAsync(string userId, CancellationToken ct = default)
    {
        var cart = await _cartRepository.GetByUserIdAsync(userId, ct);
        return cart?.TotalItemCount ?? 0;
    }

    public async Task<CartOperationResult> AddItemAsync(
        string userId,
        string productId,
        int quantity = 1,
        CancellationToken ct = default)
    {
        if (quantity <= 0)
        {
            return new CartOperationResult(false, "Quantity must be at least 1.");
        }

        var product = await _productRepository.GetByIdAsync(productId, ct);
        if (product is null || !product.IsActive)
        {
            return new CartOperationResult(false, "Product is no longer available.");
        }

        var cart = await _cartRepository.GetOrCreateByUserIdAsync(userId, ct);
        var existingItem = cart.Items.FirstOrDefault(i => i.ProductId == productId);
        var desiredQuantity = (existingItem?.Quantity ?? 0) + quantity;

        if (desiredQuantity > product.Stock)
        {
            return new CartOperationResult(
                false,
                $"Only {product.Stock} unit(s) of '{product.Name}' are currently in stock.");
        }

        if (existingItem is null)
        {
            cart.Items.Add(new CartItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = quantity
            });
        }
        else
        {
            existingItem.ProductName = product.Name;
            existingItem.UnitPrice = product.Price;
            existingItem.Quantity = desiredQuantity;
        }

        await _cartRepository.SaveAsync(cart, ct);
        return new CartOperationResult(true, $"Added '{product.Name}' to your cart.", cart);
    }

    public async Task<CartOperationResult> UpdateQuantityAsync(
        string userId,
        string productId,
        int quantity,
        CancellationToken ct = default)
    {
        var cart = await _cartRepository.GetOrCreateByUserIdAsync(userId, ct);
        var item = cart.Items.FirstOrDefault(i => i.ProductId == productId);
        if (item is null)
        {
            return new CartOperationResult(false, "Item not found in cart.", cart);
        }

        if (quantity <= 0)
        {
            cart.Items.Remove(item);
            await _cartRepository.SaveAsync(cart, ct);
            return new CartOperationResult(true, $"Removed '{item.ProductName}' from your cart.", cart);
        }

        var product = await _productRepository.GetByIdAsync(productId, ct);
        if (product is null || !product.IsActive)
        {
            return new CartOperationResult(false, "Product is no longer available.", cart);
        }

        if (quantity > product.Stock)
        {
            return new CartOperationResult(
                false,
                $"Only {product.Stock} unit(s) of '{product.Name}' are available.",
                cart);
        }

        item.ProductName = product.Name;
        item.UnitPrice = product.Price;
        item.Quantity = quantity;

        await _cartRepository.SaveAsync(cart, ct);
        return new CartOperationResult(true, $"Updated '{product.Name}' quantity to {quantity}.", cart);
    }

    public async Task<CartOperationResult> RemoveItemAsync(
        string userId,
        string productId,
        CancellationToken ct = default)
    {
        var cart = await _cartRepository.GetOrCreateByUserIdAsync(userId, ct);
        var item = cart.Items.FirstOrDefault(i => i.ProductId == productId);
        if (item is not null)
        {
            cart.Items.Remove(item);
            await _cartRepository.SaveAsync(cart, ct);
            return new CartOperationResult(true, $"Removed '{item.ProductName}' from your cart.", cart);
        }

        return new CartOperationResult(false, "Item not found in cart.", cart);
    }

    public async Task<CartOperationResult> ClearCartAsync(string userId, CancellationToken ct = default)
    {
        await _cartRepository.ClearItemsAsync(userId, ct);
        return new CartOperationResult(true, "Your shopping cart has been cleared.");
    }
}
