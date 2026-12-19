using Microsoft.Extensions.Options;
using Neo4j.Driver;
using PolyglotShop.Configuration;
using PolyglotShop.Models.Graph;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using Category = PolyglotShop.Models.Mongo.Category;

namespace PolyglotShop.Services.Implementations;

public class GraphSyncService : IGraphSyncService
{
    private readonly IDriver _driver;
    private readonly Neo4jSettings _settings;
    private readonly IUserRepository _userRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IProductRepository _productRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly ILogger<GraphSyncService> _logger;

    public GraphSyncService(
        IDriver driver,
        IOptions<Neo4jSettings> settings,
        IUserRepository userRepository,
        ICategoryRepository categoryRepository,
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        ILogger<GraphSyncService> logger)
    {
        _driver = driver;
        _settings = settings.Value;
        _userRepository = userRepository;
        _categoryRepository = categoryRepository;
        _productRepository = productRepository;
        _orderRepository = orderRepository;
        _logger = logger;
    }

    private IAsyncSession OpenSession() =>
        _driver.AsyncSession(o => o.WithDatabase(_settings.Database));

    public async Task EnsureConstraintsAsync(CancellationToken ct = default)
    {
        var constraints = new[]
        {
            "CREATE CONSTRAINT user_mongo_id IF NOT EXISTS FOR (u:User) REQUIRE u.mongoId IS UNIQUE",
            "CREATE CONSTRAINT product_mongo_id IF NOT EXISTS FOR (p:Product) REQUIRE p.mongoId IS UNIQUE",
            "CREATE CONSTRAINT category_mongo_id IF NOT EXISTS FOR (c:Category) REQUIRE c.mongoId IS UNIQUE"
        };

        try
        {
            await using var session = OpenSession();
            foreach (var cypher in constraints)
            {
                await session.ExecuteWriteAsync(async tx =>
                {
                    var cursor = await tx.RunAsync(cypher);
                    await cursor.ConsumeAsync();
                });
            }

            _logger.LogInformation("[Neo4j Sync] Verified uniqueness constraints for :User, :Product, and :Category nodes.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to ensure Neo4j uniqueness constraints.");
        }
    }

    public async Task SyncUserAsync(User user, CancellationToken ct = default)
    {
        const string cypher = """
            MERGE (u:User {mongoId: $mongoId})
            SET u.fullName = $fullName,
                u.email = $email
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new
                {
                    mongoId = user.Id,
                    fullName = user.FullName,
                    email = user.Email
                });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation(
                "[Neo4j Sync] Upserted (:User {{mongoId: '{UserId}', fullName: '{FullName}', email: '{Email}'}}).",
                user.Id, user.FullName, user.Email);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to sync User {UserId} to Neo4j.", user.Id);
        }
    }

    public async Task DeleteUserAsync(string userId, CancellationToken ct = default)
    {
        const string cypher = """
            MATCH (u:User {mongoId: $mongoId})
            DETACH DELETE u
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new { mongoId = userId });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation("[Neo4j Sync] Detached and deleted (:User {{mongoId: '{UserId}'}}) from Neo4j.", userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to delete User {UserId} from Neo4j.", userId);
        }
    }

    public async Task SyncCategoryAsync(Category category, CancellationToken ct = default)
    {
        const string cypher = """
            MERGE (c:Category {mongoId: $mongoId})
            SET c.name = $name
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new
                {
                    mongoId = category.Id,
                    name = category.Name
                });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation(
                "[Neo4j Sync] Upserted (:Category {{mongoId: '{CategoryId}', name: '{Name}'}}).",
                category.Id, category.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to sync Category {CategoryId} to Neo4j.", category.Id);
        }
    }

    public async Task DeleteCategoryAsync(string categoryId, CancellationToken ct = default)
    {
        const string cypher = """
            MATCH (c:Category {mongoId: $mongoId})
            DETACH DELETE c
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new { mongoId = categoryId });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation("[Neo4j Sync] Deleted (:Category {{mongoId: '{CategoryId}'}}).", categoryId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to delete Category {CategoryId} from Neo4j.", categoryId);
        }
    }

    public async Task SyncProductAsync(Product product, Category? category = null, CancellationToken ct = default)
    {
        category ??= await _categoryRepository.GetByIdAsync(product.CategoryId, ct);

        const string cypher = """
            MERGE (p:Product {mongoId: $productId})
            SET p.name = $productName,
                p.categoryId = $categoryId
            WITH p
            OPTIONAL MATCH (p)-[oldRel:BELONGS_TO]->(oldCat:Category)
            WHERE oldCat.mongoId <> $categoryId
            DELETE oldRel
            WITH p
            MERGE (c:Category {mongoId: $categoryId})
            ON CREATE SET c.name = $categoryName
            SET c.name = CASE WHEN $categoryName <> '' THEN $categoryName ELSE c.name END
            MERGE (p)-[:BELONGS_TO]->(c)
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new
                {
                    productId = product.Id,
                    productName = product.Name,
                    categoryId = product.CategoryId,
                    categoryName = category?.Name ?? string.Empty
                });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation(
                "[Neo4j Sync] Upserted (:Product {{mongoId: '{ProductId}', name: '{Name}'}})-[:BELONGS_TO]->(:Category {{mongoId: '{CategoryId}', name: '{CategoryName}'}}).",
                product.Id, product.Name, product.CategoryId, category?.Name ?? "Unknown");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to sync Product {ProductId} to Neo4j.", product.Id);
        }
    }

    public async Task DeleteProductAsync(string productId, CancellationToken ct = default)
    {
        const string cypher = """
            MATCH (p:Product {mongoId: $mongoId})
            DETACH DELETE p
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new { mongoId = productId });
                await cursor.ConsumeAsync();
            });

            _logger.LogInformation("[Neo4j Sync] Deleted (:Product {{mongoId: '{ProductId}'}}).", productId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to delete Product {ProductId} from Neo4j.", productId);
        }
    }

    public async Task RecordProductViewAsync(User user, Product product, CancellationToken ct = default)
    {
        const string cypher = """
            MERGE (u:User {mongoId: $userId})
            SET u.fullName = $fullName,
                u.email = $email
            MERGE (p:Product {mongoId: $productId})
            SET p.name = $productName,
                p.categoryId = $categoryId
            MERGE (u)-[r:VIEWED]->(p)
            SET r.viewCount = coalesce(r.viewCount, 0) + 1,
                r.lastViewedAt = datetime($viewedAt)
            RETURN r.viewCount AS viewCount
            """;

        try
        {
            await using var session = OpenSession();
            var viewCount = await session.ExecuteWriteAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher, new
                {
                    userId = user.Id,
                    fullName = user.FullName,
                    email = user.Email,
                    productId = product.Id,
                    productName = product.Name,
                    categoryId = product.CategoryId,
                    viewedAt = DateTime.UtcNow.ToString("O")
                });
                var record = await cursor.SingleAsync();
                return record["viewCount"].As<long>();
            });

            _logger.LogInformation(
                "[Neo4j Sync] Recorded (:User '{Email}')-[:VIEWED {{viewCount: {ViewCount}}}]->(:Product '{ProductName}').",
                user.Email, viewCount, product.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "[Neo4j Sync] Failed to record VIEWED relationship for User {UserId} and Product {ProductId}.",
                user.Id, product.Id);
        }
    }

    public async Task SyncOrderToGraphAsync(Order order, User? user = null, CancellationToken ct = default)
    {
        if (order.Items.Count == 0)
        {
            return;
        }

        user ??= await _userRepository.GetByIdAsync(order.UserId, ct);
        var productLookup = (await _productRepository.GetByIdsAsync(
                order.Items.Select(i => i.ProductId),
                activeOnly: false,
                ct))
            .ToDictionary(p => p.Id);

        // Collapse duplicate lines if any exist in an order
        var distinctItems = order.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                ProductName = g.First().ProductName,
                Quantity = g.Sum(x => x.Quantity),
                CategoryId = productLookup.TryGetValue(g.Key, out var prod) ? prod.CategoryId : string.Empty
            })
            .ToList();

        // Generate canonical unordered pairs (a.ProductId < b.ProductId) for BOUGHT_TOGETHER
        var sortedIds = distinctItems
            .Select(i => i.ProductId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        var coPurchasePairs = new List<Dictionary<string, object>>();
        for (var i = 0; i < sortedIds.Count; i++)
        {
            for (var j = i + 1; j < sortedIds.Count; j++)
            {
                coPurchasePairs.Add(new Dictionary<string, object>
                {
                    ["p1"] = sortedIds[i],
                    ["p2"] = sortedIds[j]
                });
            }
        }

        const string purchaseCypher = """
            MERGE (u:User {mongoId: $userId})
            SET u.fullName = CASE WHEN $fullName <> '' THEN $fullName ELSE coalesce(u.fullName, '') END,
                u.email = CASE WHEN $email <> '' THEN $email ELSE coalesce(u.email, '') END
            WITH u
            UNWIND $items AS item
            MERGE (p:Product {mongoId: item.productId})
            SET p.name = item.productName,
                p.categoryId = CASE WHEN item.categoryId <> '' THEN item.categoryId ELSE coalesce(p.categoryId, '') END
            MERGE (u)-[r:PURCHASED]->(p)
            SET r.totalQuantity = coalesce(r.totalQuantity, 0) + item.quantity,
                r.orderCount = coalesce(r.orderCount, 0) + 1,
                r.lastPurchasedAt = datetime($orderDate)
            """;

        const string boughtTogetherCypher = """
            UNWIND $pairs AS pair
            MATCH (a:Product {mongoId: pair.p1})
            MATCH (b:Product {mongoId: pair.p2})
            MERGE (a)-[bt:BOUGHT_TOGETHER]->(b)
            SET bt.weight = coalesce(bt.weight, 0) + 1
            """;

        try
        {
            await using var session = OpenSession();
            await session.ExecuteWriteAsync(async tx =>
            {
                var itemsParam = distinctItems.Select(i => new Dictionary<string, object>
                {
                    ["productId"] = i.ProductId,
                    ["productName"] = i.ProductName,
                    ["quantity"] = i.Quantity,
                    ["categoryId"] = i.CategoryId
                }).ToList();

                var pCursor = await tx.RunAsync(purchaseCypher, new
                {
                    userId = order.UserId,
                    fullName = user?.FullName ?? string.Empty,
                    email = user?.Email ?? string.Empty,
                    orderDate = order.OrderDate.ToUniversalTime().ToString("O"),
                    items = itemsParam
                });
                await pCursor.ConsumeAsync();

                if (coPurchasePairs.Count > 0)
                {
                    var btCursor = await tx.RunAsync(boughtTogetherCypher, new { pairs = coPurchasePairs });
                    await btCursor.ConsumeAsync();
                }
            });

            _logger.LogInformation(
                "[Neo4j Sync] Synced Order {OrderId} for User '{UserEmail}': upserted {PurchasedCount} PURCHASED edges and incremented {PairCount} BOUGHT_TOGETHER pairs.",
                order.Id,
                user?.Email ?? order.UserId,
                distinctItems.Count,
                coPurchasePairs.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to sync Order {OrderId} to Neo4j.", order.Id);
        }
    }

    public async Task FullSyncFromMongoAsync(bool resetOrderDerivedEdges = true, CancellationToken ct = default)
    {
        _logger.LogInformation(
            "[Neo4j Sync] Starting batched full MongoDB -> Neo4j synchronization (resetOrderDerivedEdges={Reset})...",
            resetOrderDerivedEdges);

        await EnsureConstraintsAsync(ct);

        var categories = await _categoryRepository.GetAllAsync(ct);
        var products = await _productRepository.GetAllAsync(activeOnly: false, ct);
        var users = await _userRepository.GetAllAsync(ct);
        var orders = await _orderRepository.GetAllAsync(ct);

        var activeOrders = orders
            .Where(o => !string.Equals(o.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
            .ToList();

        try
        {
            await using var session = OpenSession();

            if (resetOrderDerivedEdges)
            {
                await session.ExecuteWriteAsync(async tx =>
                {
                    var cursor = await tx.RunAsync("""
                        MATCH ()-[r:PURCHASED|BOUGHT_TOGETHER]->()
                        DELETE r
                        """);
                    await cursor.ConsumeAsync();
                });

                _logger.LogInformation("[Neo4j Sync] Reset existing PURCHASED and BOUGHT_TOGETHER edges prior to idempotent replay.");
            }

            // 1. Batch-upsert Categories
            if (categories.Count > 0)
            {
                var catParams = categories.Select(c => new Dictionary<string, object>
                {
                    ["mongoId"] = c.Id,
                    ["name"] = c.Name
                }).ToList();

                await session.ExecuteWriteAsync(async tx =>
                {
                    var cursor = await tx.RunAsync("""
                        UNWIND $categories AS cat
                        MERGE (c:Category {mongoId: cat.mongoId})
                        SET c.name = cat.name
                        """, new { categories = catParams });
                    await cursor.ConsumeAsync();
                });
            }

            // 2. Batch-upsert Products and BELONGS_TO relationships
            if (products.Count > 0)
            {
                var prodParams = products.Select(p => new Dictionary<string, object>
                {
                    ["mongoId"] = p.Id,
                    ["name"] = p.Name,
                    ["categoryId"] = p.CategoryId
                }).ToList();

                await session.ExecuteWriteAsync(async tx =>
                {
                    var cursor = await tx.RunAsync("""
                        UNWIND $products AS prod
                        MERGE (p:Product {mongoId: prod.mongoId})
                        SET p.name = prod.name,
                            p.categoryId = prod.categoryId
                        WITH p, prod
                        OPTIONAL MATCH (p)-[oldRel:BELONGS_TO]->(oldCat:Category)
                        WHERE oldCat.mongoId <> prod.categoryId
                        DELETE oldRel
                        WITH p, prod
                        MATCH (c:Category {mongoId: prod.categoryId})
                        MERGE (p)-[:BELONGS_TO]->(c)
                        """, new { products = prodParams });
                    await cursor.ConsumeAsync();
                });
            }

            // 3. Batch-upsert Users
            if (users.Count > 0)
            {
                var userParams = users.Select(u => new Dictionary<string, object>
                {
                    ["mongoId"] = u.Id,
                    ["fullName"] = u.FullName,
                    ["email"] = u.Email
                }).ToList();

                await session.ExecuteWriteAsync(async tx =>
                {
                    var cursor = await tx.RunAsync("""
                        UNWIND $users AS usr
                        MERGE (u:User {mongoId: usr.mongoId})
                        SET u.fullName = usr.fullName,
                            u.email = usr.email
                        """, new { users = userParams });
                    await cursor.ConsumeAsync();
                });
            }

            // 4. Replay active Orders to create PURCHASED and BOUGHT_TOGETHER edges
            var userMap = users.ToDictionary(u => u.Id);
            foreach (var order in activeOrders)
            {
                userMap.TryGetValue(order.UserId, out var orderUser);
                await SyncOrderToGraphAsync(order, orderUser, ct);
            }

            _logger.LogInformation(
                "[Neo4j Sync] Batched full sync complete: {Categories} categories, {Products} products, {Users} users, {Orders} active orders.",
                categories.Count, products.Count, users.Count, activeOrders.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed during batched full MongoDB -> Neo4j sync.");
        }
    }

    public async Task<GraphStats> GetGraphStatsAsync(CancellationToken ct = default)
    {
        const string cypher = """
            CALL () { MATCH (u:User) RETURN count(u) AS users }
            CALL () { MATCH (p:Product) RETURN count(p) AS products }
            CALL () { MATCH (c:Category) RETURN count(c) AS categories }
            CALL () { MATCH ()-[r:BELONGS_TO]->() RETURN count(r) AS belongsTo }
            CALL () { MATCH ()-[r:PURCHASED]->() RETURN count(r) AS purchased }
            CALL () { MATCH ()-[r:BOUGHT_TOGETHER]->() RETURN count(r) AS boughtTogether }
            CALL () { MATCH ()-[r:VIEWED]->() RETURN count(r) AS viewed }
            RETURN users, products, categories, belongsTo, purchased, boughtTogether, viewed
            """;

        try
        {
            await using var session = OpenSession();
            return await session.ExecuteReadAsync(async tx =>
            {
                var cursor = await tx.RunAsync(cypher);
                var record = await cursor.SingleAsync();
                return new GraphStats
                {
                    IsConnected = true,
                    UserNodes = record["users"].As<long>(),
                    ProductNodes = record["products"].As<long>(),
                    CategoryNodes = record["categories"].As<long>(),
                    BelongsToRelationships = record["belongsTo"].As<long>(),
                    PurchasedRelationships = record["purchased"].As<long>(),
                    BoughtTogetherRelationships = record["boughtTogether"].As<long>(),
                    ViewedRelationships = record["viewed"].As<long>()
                };
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Neo4j Sync] Failed to query live Neo4j graph statistics.");
            return new GraphStats
            {
                IsConnected = false,
                ErrorMessage = ex.Message
            };
        }
    }
}
