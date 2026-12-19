using MongoDB.Bson;
using MongoDB.Driver;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;

namespace PolyglotShop.Repositories.Implementations;

public class UserRepository : IUserRepository
{
    private readonly MongoDbContext _context;
    private readonly ILogger<UserRepository> _logger;

    public UserRepository(MongoDbContext context, ILogger<UserRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<User?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        return await _context.Users.Find(u => u.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task<User?> GetByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return await _context.Users.Find(u => u.Email == normalized).FirstOrDefaultAsync(ct);
    }

    public async Task<List<User>> GetAllAsync(CancellationToken ct = default) =>
        await _context.Users.Find(FilterDefinition<User>.Empty).SortBy(u => u.CreatedAt).ToListAsync(ct);

    public async Task<List<User>> GetByIdsAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct().ToList();
        if (validIds.Count == 0)
        {
            return new List<User>();
        }

        var filter = Builders<User>.Filter.In(u => u.Id, validIds);
        return await _context.Users.Find(filter).ToListAsync(ct);
    }

    public async Task<User> CreateAsync(User user, CancellationToken ct = default)
    {
        user.Email = user.Email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(user.Id))
        {
            user.Id = ObjectId.GenerateNewId().ToString();
        }

        await _context.Users.InsertOneAsync(user, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Inserted User {UserId} ({Email}, Role={Role}).",
            user.Id, user.Email, user.Role);

        return user;
    }

    public async Task UpdateAsync(User user, CancellationToken ct = default)
    {
        user.Email = user.Email.Trim().ToLowerInvariant();
        await _context.Users.ReplaceOneAsync(u => u.Id == user.Id, user, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Updated User {UserId} (FullName='{FullName}', Email='{Email}').",
            user.Id, user.FullName, user.Email);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return;
        }

        await _context.Users.DeleteOneAsync(u => u.Id == id, ct);
        _logger.LogInformation("[MongoDB] Deleted User {UserId}.", id);
    }

    public Task<long> CountAsync(CancellationToken ct = default) =>
        _context.Users.CountDocumentsAsync(FilterDefinition<User>.Empty, cancellationToken: ct);
}
