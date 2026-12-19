using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;

namespace PolyglotShop.Repositories.Implementations;

public class ProductRepository : IProductRepository
{
    private readonly MongoDbContext _context;
    private readonly ILogger<ProductRepository> _logger;

    public ProductRepository(MongoDbContext context, ILogger<ProductRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<Product>> GetAllAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        var filter = activeOnly
            ? Builders<Product>.Filter.Eq(p => p.IsActive, true)
            : FilterDefinition<Product>.Empty;

        return await _context.Products.Find(filter).SortBy(p => p.Name).ToListAsync(ct);
    }

    public async Task<List<Product>> SearchAsync(
        string? query,
        string? categoryId,
        bool activeOnly = true,
        CancellationToken ct = default)
    {
        var combined = BuildSearchFilter(query, categoryId, activeOnly);
        var products = await _context.Products.Find(combined).SortBy(p => p.Name).ToListAsync(ct);

        _logger.LogInformation(
            "[MongoDB] Catalog search (Query='{Query}', CategoryId='{CategoryId}') returned {Count} products.",
            query ?? string.Empty, categoryId ?? string.Empty, products.Count);

        return products;
    }

    public async Task<(List<Product> Items, long TotalCount)> SearchPagedAsync(
        string? query,
        string? categoryId,
        int page = 1,
        int pageSize = 12,
        bool activeOnly = true,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        string? sortBy = null,
        bool inStockOnly = false,
        CancellationToken ct = default)
    {
        var safePage = Math.Max(1, page);
        var safeSize = Math.Clamp(pageSize, 1, 48);
        var combined = BuildSearchFilter(query, categoryId, activeOnly, minPrice, maxPrice, inStockOnly);

        var totalCount = await _context.Products.CountDocumentsAsync(combined, cancellationToken: ct);
        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)safeSize);
        if (safePage > totalPages)
        {
            safePage = totalPages;
        }

        var sortDefinition = sortBy switch
        {
            "price_asc" => Builders<Product>.Sort.Ascending(p => p.Price).Ascending(p => p.Name),
            "price_desc" => Builders<Product>.Sort.Descending(p => p.Price).Ascending(p => p.Name),
            "stock_desc" => Builders<Product>.Sort.Descending(p => p.Stock).Ascending(p => p.Name),
            _ => Builders<Product>.Sort.Ascending(p => p.Name)
        };

        var items = await _context.Products
            .Find(combined)
            .Sort(sortDefinition)
            .Skip((safePage - 1) * safeSize)
            .Limit(safeSize)
            .ToListAsync(ct);

        _logger.LogInformation(
            "[MongoDB] Paged catalog search (Query='{Query}', CategoryId='{CategoryId}', MinPrice={MinPrice}, MaxPrice={MaxPrice}, Sort='{SortBy}', InStockOnly={InStockOnly}, Page={Page}/{TotalPages}) returned {Count}/{Total} products.",
            query ?? string.Empty, categoryId ?? string.Empty, minPrice, maxPrice, sortBy ?? "name", inStockOnly, safePage, totalPages, items.Count, totalCount);

        return (items, totalCount);
    }

    private static FilterDefinition<Product> BuildSearchFilter(
        string? query,
        string? categoryId,
        bool activeOnly,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool inStockOnly = false)
    {
        var filters = new List<FilterDefinition<Product>>();

        if (activeOnly)
        {
            filters.Add(Builders<Product>.Filter.Eq(p => p.IsActive, true));
        }

        if (!string.IsNullOrWhiteSpace(categoryId) && ObjectId.TryParse(categoryId, out _))
        {
            filters.Add(Builders<Product>.Filter.Eq(p => p.CategoryId, categoryId));
        }

        if (minPrice.HasValue && minPrice.Value >= 0)
        {
            filters.Add(Builders<Product>.Filter.Gte(p => p.Price, minPrice.Value));
        }

        if (maxPrice.HasValue && maxPrice.Value >= 0)
        {
            filters.Add(Builders<Product>.Filter.Lte(p => p.Price, maxPrice.Value));
        }

        if (inStockOnly)
        {
            filters.Add(Builders<Product>.Filter.Gt(p => p.Stock, 0));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var escaped = Regex.Escape(query.Trim());
            var regex = new BsonRegularExpression(escaped, "i");
            var nameFilter = Builders<Product>.Filter.Regex(p => p.Name, regex);
            var descFilter = Builders<Product>.Filter.Regex(p => p.Description, regex);
            filters.Add(Builders<Product>.Filter.Or(nameFilter, descFilter));
        }

        return filters.Count == 0
            ? FilterDefinition<Product>.Empty
            : Builders<Product>.Filter.And(filters);
    }

    public async Task<Product?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        return await _context.Products.Find(p => p.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task<List<Product>> GetByIdsAsync(
        IEnumerable<string> ids,
        bool activeOnly = true,
        CancellationToken ct = default)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct().ToList();
        if (validIds.Count == 0)
        {
            return new List<Product>();
        }

        var filter = Builders<Product>.Filter.In(p => p.Id, validIds);
        if (activeOnly)
        {
            filter = Builders<Product>.Filter.And(filter, Builders<Product>.Filter.Eq(p => p.IsActive, true));
        }

        var results = await _context.Products.Find(filter).ToListAsync(ct);
        _logger.LogInformation(
            "[MongoDB] Hydrated {FoundCount}/{RequestedCount} products by IDs.",
            results.Count, validIds.Count);

        return results;
    }

    public async Task<List<Product>> GetByCategoryAsync(
        string categoryId,
        string? excludeProductId = null,
        int limit = 4,
        CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(categoryId, out _))
        {
            return new List<Product>();
        }

        var filters = new List<FilterDefinition<Product>>
        {
            Builders<Product>.Filter.Eq(p => p.CategoryId, categoryId),
            Builders<Product>.Filter.Eq(p => p.IsActive, true)
        };

        if (!string.IsNullOrWhiteSpace(excludeProductId) && ObjectId.TryParse(excludeProductId, out _))
        {
            filters.Add(Builders<Product>.Filter.Ne(p => p.Id, excludeProductId));
        }

        return await _context.Products
            .Find(Builders<Product>.Filter.And(filters))
            .Limit(limit)
            .ToListAsync(ct);
    }

    public async Task<Product> CreateAsync(Product product, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(product.Id))
        {
            product.Id = ObjectId.GenerateNewId().ToString();
        }

        await _context.Products.InsertOneAsync(product, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Inserted Product {ProductId} ('{Name}', Price={Price:C}, Stock={Stock}, CategoryId={CategoryId}).",
            product.Id, product.Name, product.Price, product.Stock, product.CategoryId);

        return product;
    }

    public async Task UpdateAsync(Product product, CancellationToken ct = default)
    {
        await _context.Products.ReplaceOneAsync(p => p.Id == product.Id, product, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Updated Product {ProductId} ('{Name}', Price={Price:C}, Stock={Stock}, IsActive={IsActive}).",
            product.Id, product.Name, product.Price, product.Stock, product.IsActive);
    }

    public async Task<bool> TryDecrementStockAsync(string productId, int quantity, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(productId, out _) || quantity <= 0)
        {
            return false;
        }

        // Atomic conditional decrement to prevent overselling under concurrent checkouts.
        var filter = Builders<Product>.Filter.And(
            Builders<Product>.Filter.Eq(p => p.Id, productId),
            Builders<Product>.Filter.Eq(p => p.IsActive, true),
            Builders<Product>.Filter.Gte(p => p.Stock, quantity));

        var update = Builders<Product>.Update.Inc(p => p.Stock, -quantity);
        var result = await _context.Products.UpdateOneAsync(filter, update, cancellationToken: ct);

        if (result.ModifiedCount == 1)
        {
            _logger.LogInformation(
                "[MongoDB] Decremented stock for Product {ProductId} by {Quantity}.",
                productId, quantity);
            return true;
        }

        _logger.LogWarning(
            "[MongoDB] Stock decrement failed for Product {ProductId} (Requested={Quantity}, insufficient stock or inactive).",
            productId, quantity);
        return false;
    }

    public async Task IncrementStockAsync(string productId, int quantity, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(productId, out _) || quantity <= 0)
        {
            return;
        }

        var update = Builders<Product>.Update.Inc(p => p.Stock, quantity);
        await _context.Products.UpdateOneAsync(p => p.Id == productId, update, cancellationToken: ct);
        _logger.LogInformation(
            "[MongoDB] Restored stock for Product {ProductId} by +{Quantity}.",
            productId, quantity);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return;
        }

        await _context.Products.DeleteOneAsync(p => p.Id == id, ct);
        _logger.LogInformation("[MongoDB] Deleted Product {ProductId}.", id);
    }

    public Task<long> CountAsync(CancellationToken ct = default) =>
        _context.Products.CountDocumentsAsync(FilterDefinition<Product>.Empty, cancellationToken: ct);
}
