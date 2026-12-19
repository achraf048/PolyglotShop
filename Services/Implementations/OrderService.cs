using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;

namespace PolyglotShop.Services.Implementations;

public class OrderService : IOrderService
{
    private readonly IUserRepository _userRepository;
    private readonly ICartRepository _cartRepository;
    private readonly IProductRepository _productRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IGraphSyncService _graphSyncService;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        IUserRepository userRepository,
        ICartRepository cartRepository,
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        IGraphSyncService graphSyncService,
        ILogger<OrderService> logger)
    {
        _userRepository = userRepository;
        _cartRepository = cartRepository;
        _productRepository = productRepository;
        _orderRepository = orderRepository;
        _graphSyncService = graphSyncService;
        _logger = logger;
    }

    public async Task<CheckoutResult> CheckoutAsync(string userId, CancellationToken ct = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, ct);
        if (user is null)
        {
            return new CheckoutResult(false, null, "User account not found.");
        }

        var cart = await _cartRepository.GetByUserIdAsync(userId, ct);
        if (cart is null || cart.Items.Count == 0)
        {
            return new CheckoutResult(false, null, "Your shopping cart is empty.");
        }

        _logger.LogInformation(
            "[Checkout] Starting checkout pipeline for User '{Email}' ({ItemCount} line items)...",
            user.Email, cart.Items.Count);

        // 1. Validate availability and current pricing against MongoDB Products collection
        var snapshotItems = new List<OrderItem>();
        foreach (var cartItem in cart.Items)
        {
            var product = await _productRepository.GetByIdAsync(cartItem.ProductId, ct);
            if (product is null || !product.IsActive)
            {
                return new CheckoutResult(
                    false,
                    null,
                    $"'{cartItem.ProductName}' is no longer available. Please remove it from your cart.");
            }

            if (product.Stock < cartItem.Quantity)
            {
                return new CheckoutResult(
                    false,
                    null,
                    $"Insufficient stock for '{product.Name}' (Requested: {cartItem.Quantity}, Available: {product.Stock}).");
            }

            snapshotItems.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = cartItem.Quantity
            });
        }

        // 2. Atomically decrement stock in MongoDB with compensating rollback on partial failure
        var decremented = new List<(string ProductId, int Quantity)>();
        foreach (var item in snapshotItems)
        {
            var ok = await _productRepository.TryDecrementStockAsync(item.ProductId, item.Quantity, ct);
            if (!ok)
            {
                foreach (var rollback in decremented)
                {
                    await _productRepository.IncrementStockAsync(rollback.ProductId, rollback.Quantity, ct);
                }

                return new CheckoutResult(
                    false,
                    null,
                    $"Stock changed during checkout for '{item.ProductName}'. Please review your cart and try again.");
            }

            decremented.Add((item.ProductId, item.Quantity));
        }

        // 3. Create immutable Order snapshot document in MongoDB
        var order = new Order
        {
            UserId = user.Id,
            OrderDate = DateTime.UtcNow,
            Status = OrderStatuses.Pending,
            TotalAmount = snapshotItems.Sum(i => i.UnitPrice * i.Quantity),
            Items = snapshotItems
        };

        await _orderRepository.CreateAsync(order, ct);

        // 4. Clear user's 1-to-1 Cart items in MongoDB
        await _cartRepository.ClearItemsAsync(user.Id, ct);

        // 5. Automatically synchronize Order -> Neo4j (User, Product, PURCHASED, BOUGHT_TOGETHER)
        await _graphSyncService.SyncOrderToGraphAsync(order, user, ct);

        _logger.LogInformation(
            "[Checkout] Completed Order {OrderId} for User '{Email}' (Total={Total:C}) and synced to Neo4j.",
            order.Id, user.Email, order.TotalAmount);

        return new CheckoutResult(true, order, $"Order #{order.Id[^6..].ToUpperInvariant()} placed successfully!");
    }

    public async Task<bool> UpdateOrderStatusAsync(string orderId, string newStatus, CancellationToken ct = default)
    {
        if (!OrderStatuses.All.Contains(newStatus))
        {
            return false;
        }

        var order = await _orderRepository.GetByIdAsync(orderId, ct);
        if (order is null)
        {
            return false;
        }

        await _orderRepository.UpdateStatusAsync(orderId, newStatus, ct);
        return true;
    }

    public async Task<bool> CancelOrderAsync(string orderId, string actingUserId, bool isAdmin, CancellationToken ct = default)
    {
        var order = await _orderRepository.GetByIdAsync(orderId, ct);
        if (order is null)
        {
            return false;
        }

        if (!isAdmin && !string.Equals(order.UserId, actingUserId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!isAdmin && !string.Equals(order.Status, OrderStatuses.Pending, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(order.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Restore stock for each line item in MongoDB when cancelling an active order
        foreach (var item in order.Items)
        {
            await _productRepository.IncrementStockAsync(item.ProductId, item.Quantity, ct);
        }

        await _orderRepository.UpdateStatusAsync(orderId, OrderStatuses.Cancelled, ct);
        _logger.LogInformation(
            "[Orders] Order {OrderId} cancelled by User {UserId} (IsAdmin={IsAdmin}); restored stock for {Count} line items.",
            orderId, actingUserId, isAdmin, order.Items.Count);
        return true;
    }
}
