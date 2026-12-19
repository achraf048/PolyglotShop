using MongoDB.Bson;
using MongoDB.Driver;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;

namespace PolyglotShop.Repositories.Implementations;

public class OrderRepository : IOrderRepository
{
    private readonly MongoDbContext _context;
    private readonly ILogger<OrderRepository> _logger;

    public OrderRepository(MongoDbContext context, ILogger<OrderRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<Order>> GetAllAsync(CancellationToken ct = default) =>
        await _context.Orders
            .Find(FilterDefinition<Order>.Empty)
            .SortByDescending(o => o.OrderDate)
            .ToListAsync(ct);

    public async Task<List<Order>> GetByUserIdAsync(string userId, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(userId, out _))
        {
            return new List<Order>();
        }

        return await _context.Orders
            .Find(o => o.UserId == userId)
            .SortByDescending(o => o.OrderDate)
            .ToListAsync(ct);
    }

    public async Task<Order?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        return await _context.Orders.Find(o => o.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task<Order> CreateAsync(Order order, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(order.Id))
        {
            order.Id = ObjectId.GenerateNewId().ToString();
        }

        await _context.Orders.InsertOneAsync(order, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Inserted Order {OrderId} for User {UserId} ({ItemCount} items, Total={Total:C}, Status={Status}).",
            order.Id, order.UserId, order.Items.Count, order.TotalAmount, order.Status);

        return order;
    }

    public async Task UpdateStatusAsync(string orderId, string newStatus, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(orderId, out _))
        {
            return;
        }

        var update = Builders<Order>.Update.Set(o => o.Status, newStatus);
        await _context.Orders.UpdateOneAsync(o => o.Id == orderId, update, cancellationToken: ct);
        _logger.LogInformation("[MongoDB] Updated Order {OrderId} status -> {Status}.", orderId, newStatus);
    }

    public Task<long> CountAsync(CancellationToken ct = default) =>
        _context.Orders.CountDocumentsAsync(FilterDefinition<Order>.Empty, cancellationToken: ct);
}
