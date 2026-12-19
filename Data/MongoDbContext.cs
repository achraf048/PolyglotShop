using Microsoft.Extensions.Options;
using MongoDB.Driver;
using PolyglotShop.Configuration;
using PolyglotShop.Models.Graph;
using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Data;

public class MongoDbContext
{
    private readonly IMongoDatabase _database;
    private readonly ILogger<MongoDbContext> _logger;

    public MongoDbContext(
        IMongoClient mongoClient,
        IOptions<MongoDbSettings> settings,
        ILogger<MongoDbContext> logger)
    {
        _logger = logger;
        _database = mongoClient.GetDatabase(settings.Value.DatabaseName);
    }

    public IMongoCollection<User> Users => _database.GetCollection<User>("Users");
    public IMongoCollection<Category> Categories => _database.GetCollection<Category>("Categories");
    public IMongoCollection<Product> Products => _database.GetCollection<Product>("Products");
    public IMongoCollection<Cart> Carts => _database.GetCollection<Cart>("Carts");
    public IMongoCollection<Order> Orders => _database.GetCollection<Order>("Orders");

    public async Task EnsureIndexesAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("[MongoDB] Ensuring unique and lookup indexes across collections...");

        var userEmailIndex = new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_users_email" });
        await Users.Indexes.CreateOneAsync(userEmailIndex, cancellationToken: ct);

        var cartUserIndex = new CreateIndexModel<Cart>(
            Builders<Cart>.IndexKeys.Ascending(c => c.UserId),
            new CreateIndexOptions { Unique = true, Name = "ux_carts_userId" });
        await Carts.Indexes.CreateOneAsync(cartUserIndex, cancellationToken: ct);

        var productCategoryIndex = new CreateIndexModel<Product>(
            Builders<Product>.IndexKeys.Ascending(p => p.CategoryId),
            new CreateIndexOptions { Name = "ix_products_categoryId" });
        await Products.Indexes.CreateOneAsync(productCategoryIndex, cancellationToken: ct);

        var orderUserDateIndex = new CreateIndexModel<Order>(
            Builders<Order>.IndexKeys.Ascending(o => o.UserId).Descending(o => o.OrderDate),
            new CreateIndexOptions { Name = "ix_orders_userId_orderDate" });
        await Orders.Indexes.CreateOneAsync(orderUserDateIndex, cancellationToken: ct);

        _logger.LogInformation("[MongoDB] Indexes verified: ux_users_email, ux_carts_userId, ix_products_categoryId, ix_orders_userId_orderDate.");
    }

    public async Task<MongoStats> GetStatsAsync(CancellationToken ct = default)
    {
        try
        {
            var usersTask = Users.CountDocumentsAsync(FilterDefinition<User>.Empty, cancellationToken: ct);
            var categoriesTask = Categories.CountDocumentsAsync(FilterDefinition<Category>.Empty, cancellationToken: ct);
            var productsTask = Products.CountDocumentsAsync(FilterDefinition<Product>.Empty, cancellationToken: ct);
            var cartsTask = Carts.CountDocumentsAsync(FilterDefinition<Cart>.Empty, cancellationToken: ct);
            var ordersTask = Orders.CountDocumentsAsync(FilterDefinition<Order>.Empty, cancellationToken: ct);

            await Task.WhenAll(usersTask, categoriesTask, productsTask, cartsTask, ordersTask);

            return new MongoStats
            {
                IsConnected = true,
                UsersCount = usersTask.Result,
                CategoriesCount = categoriesTask.Result,
                ProductsCount = productsTask.Result,
                CartsCount = cartsTask.Result,
                OrdersCount = ordersTask.Result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[MongoDB] Failed to retrieve collection counts.");
            return new MongoStats
            {
                IsConnected = false,
                ErrorMessage = ex.Message
            };
        }
    }
}
