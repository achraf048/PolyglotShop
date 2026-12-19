using MongoDB.Bson;
using MongoDB.Driver;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;

namespace PolyglotShop.Repositories.Implementations;

public class CartRepository : ICartRepository
{
    private readonly MongoDbContext _context;
    private readonly ILogger<CartRepository> _logger;

    public CartRepository(MongoDbContext context, ILogger<CartRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<Cart?> GetByUserIdAsync(string userId, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(userId, out _))
        {
            return null;
        }

        return await _context.Carts.Find(c => c.UserId == userId).FirstOrDefaultAsync(ct);
    }

    public async Task<Cart> GetOrCreateByUserIdAsync(string userId, CancellationToken ct = default)
    {
        var existing = await GetByUserIdAsync(userId, ct);
        if (existing is not null)
        {
            return existing;
        }

        var cart = new Cart
        {
            Id = ObjectId.GenerateNewId().ToString(),
            UserId = userId,
            UpdatedAt = DateTime.UtcNow,
            Items = new List<CartItem>()
        };

        try
        {
            await _context.Carts.InsertOneAsync(cart, cancellationToken: ct);
            _logger.LogInformation(
                "[MongoDB] Created 1-to-1 Cart {CartId} for User {UserId}.",
                cart.Id, userId);
            return cart;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Handle rare concurrent cart creation race gracefully.
            return (await GetByUserIdAsync(userId, ct))!;
        }
    }

    public async Task SaveAsync(Cart cart, CancellationToken ct = default)
    {
        cart.UpdatedAt = DateTime.UtcNow;
        await _context.Carts.ReplaceOneAsync(
            c => c.UserId == cart.UserId,
            cart,
            new ReplaceOptions { IsUpsert = true },
            ct);

        _logger.LogInformation(
            "[MongoDB] Saved Cart {CartId} for User {UserId} ({ItemCount} distinct items, Total={Total:C}).",
            cart.Id, cart.UserId, cart.Items.Count, cart.TotalAmount);
    }

    public async Task ClearItemsAsync(string userId, CancellationToken ct = default)
    {
        var update = Builders<Cart>.Update
            .Set(c => c.Items, new List<CartItem>())
            .Set(c => c.UpdatedAt, DateTime.UtcNow);

        await _context.Carts.UpdateOneAsync(c => c.UserId == userId, update, cancellationToken: ct);
        _logger.LogInformation("[MongoDB] Cleared Cart items for User {UserId}.", userId);
    }

    public async Task DeleteByUserIdAsync(string userId, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(userId, out _))
        {
            return;
        }

        await _context.Carts.DeleteOneAsync(c => c.UserId == userId, ct);
        _logger.LogInformation("[MongoDB] Deleted 1-to-1 Cart for User {UserId}.", userId);
    }
}
