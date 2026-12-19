using MongoDB.Bson;
using MongoDB.Driver;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;

namespace PolyglotShop.Repositories.Implementations;

public class CategoryRepository : ICategoryRepository
{
    private readonly MongoDbContext _context;
    private readonly ILogger<CategoryRepository> _logger;

    public CategoryRepository(MongoDbContext context, ILogger<CategoryRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<Category>> GetAllAsync(CancellationToken ct = default) =>
        await _context.Categories.Find(FilterDefinition<Category>.Empty).SortBy(c => c.Name).ToListAsync(ct);

    public async Task<Category?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        return await _context.Categories.Find(c => c.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task<Category> CreateAsync(Category category, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(category.Id))
        {
            category.Id = ObjectId.GenerateNewId().ToString();
        }

        await _context.Categories.InsertOneAsync(category, cancellationToken: ct);
        _logger.LogInformation("[MongoDB] Inserted Category {CategoryId} ({Name}).", category.Id, category.Name);
        return category;
    }

    public async Task UpdateAsync(Category category, CancellationToken ct = default)
    {
        await _context.Categories.ReplaceOneAsync(c => c.Id == category.Id, category, cancellationToken: ct);
        _logger.LogInformation("[MongoDB] Updated Category {CategoryId} ({Name}).", category.Id, category.Name);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return;
        }

        await _context.Categories.DeleteOneAsync(c => c.Id == id, ct);
        _logger.LogInformation("[MongoDB] Deleted Category {CategoryId}.", id);
    }

    public Task<long> CountAsync(CancellationToken ct = default) =>
        _context.Categories.CountDocumentsAsync(FilterDefinition<Category>.Empty, cancellationToken: ct);
}
