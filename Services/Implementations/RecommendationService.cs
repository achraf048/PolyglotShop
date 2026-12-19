using Microsoft.Extensions.Options;
using Neo4j.Driver;
using PolyglotShop.Configuration;
using PolyglotShop.Models.Graph;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Services.Implementations;

public class RecommendationService : IRecommendationService
{
    private readonly IDriver _driver;
    private readonly Neo4jSettings _settings;
    private readonly IProductRepository _productRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ILogger<RecommendationService> _logger;

    public RecommendationService(
        IDriver driver,
        IOptions<Neo4jSettings> settings,
        IProductRepository productRepository,
        ICategoryRepository categoryRepository,
        ILogger<RecommendationService> logger)
    {
        _driver = driver;
        _settings = settings.Value;
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _logger = logger;
    }

    public async Task<List<RecommendedProductViewModel>> GetRecommendationsForProductAsync(
        string productId,
        string? currentUserId,
        int limit = 4,
        CancellationToken ct = default)
    {
        var hits = new List<GraphRecommendationHit>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal) { productId };

        try
        {
            await using var session = _driver.AsyncSession(o => o.WithDatabase(_settings.Database));

            // 1. Direct Frequently Bought Together traversal via BOUGHT_TOGETHER edge weights
            const string boughtTogetherCypher = """
                MATCH (p:Product {mongoId: $productId})-[r:BOUGHT_TOGETHER]-(rec:Product)
                WHERE rec.mongoId <> $productId
                RETURN rec.mongoId AS productId, r.weight AS score, 'Frequently Bought Together' AS reason
                ORDER BY r.weight DESC
                LIMIT $limit
                """;

            _logger.LogInformation(
                "[Neo4j Recommendation] Executing BOUGHT_TOGETHER query for ProductId={ProductId} | Cypher: {Cypher}",
                productId, OneLine(boughtTogetherCypher));

            var btHits = await RunRecommendationQueryAsync(session, boughtTogetherCypher, new
            {
                productId,
                limit
            });
            AppendUniqueHits(hits, seenIds, btHits, limit);

            // 2. Multi-hop collaborative filtering: users who bought/viewed this product also purchased...
            if (hits.Count < limit)
            {
                var remaining = limit - hits.Count;
                const string collaborativeCypher = """
                    MATCH (target:Product {mongoId: $productId})<-[:PURCHASED|VIEWED]-(other:User)-[rel:PURCHASED]->(rec:Product)
                    WHERE rec.mongoId <> $productId
                      AND NOT rec.mongoId IN $excludeIds
                      AND ($userId IS NULL OR other.mongoId <> $userId)
                    RETURN rec.mongoId AS productId,
                           sum(coalesce(rel.orderCount, 1)) AS score,
                           'Customers Also Bought' AS reason
                    ORDER BY score DESC
                    LIMIT $limit
                    """;

                _logger.LogInformation(
                    "[Neo4j Recommendation] Executing Collaborative Filtering query for ProductId={ProductId}, UserId={UserId} | Cypher: {Cypher}",
                    productId, currentUserId ?? "anonymous", OneLine(collaborativeCypher));

                var collabHits = await RunRecommendationQueryAsync(session, collaborativeCypher, new
                {
                    productId,
                    userId = currentUserId,
                    excludeIds = seenIds.ToList(),
                    limit = remaining
                });
                AppendUniqueHits(hits, seenIds, collabHits, limit);
            }

            // 3. Same-category graph traversal fallback inside Neo4j
            if (hits.Count < limit)
            {
                var remaining = limit - hits.Count;
                const string sameCategoryCypher = """
                    MATCH (p:Product {mongoId: $productId})-[:BELONGS_TO]->(c:Category)<-[:BELONGS_TO]-(rec:Product)
                    WHERE rec.mongoId <> $productId
                      AND NOT rec.mongoId IN $excludeIds
                    RETURN rec.mongoId AS productId,
                           1 AS score,
                           'More in ' + c.name AS reason
                    LIMIT $limit
                    """;

                _logger.LogInformation(
                    "[Neo4j Recommendation] Executing Same-Category Graph Fallback for ProductId={ProductId} | Cypher: {Cypher}",
                    productId, OneLine(sameCategoryCypher));

                var catHits = await RunRecommendationQueryAsync(session, sameCategoryCypher, new
                {
                    productId,
                    excludeIds = seenIds.ToList(),
                    limit = remaining
                });
                AppendUniqueHits(hits, seenIds, catHits, limit);
            }

            _logger.LogInformation(
                "[Neo4j Recommendation] Graph returned {Count} candidate product IDs for ProductId={ProductId}: [{Ids}]",
                hits.Count, productId, string.Join(", ", hits.Select(h => $"{h.ProductId}({h.Reason}:{h.Score})")));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "[Neo4j Recommendation] Neo4j query unavailable for ProductId={ProductId}; falling back to MongoDB category query.",
                productId);
        }

        // 4. Hydrate full product documents (Price, Stock, ImageUrl, Description) from MongoDB
        var categories = (await _categoryRepository.GetAllAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        var recommended = new List<RecommendedProductViewModel>();

        if (hits.Count > 0)
        {
            var hydratedProducts = await _productRepository.GetByIdsAsync(
                hits.Select(h => h.ProductId),
                activeOnly: true,
                ct);
            var productMap = hydratedProducts.ToDictionary(p => p.Id);

            foreach (var hit in hits)
            {
                if (productMap.TryGetValue(hit.ProductId, out var prod))
                {
                    recommended.Add(new RecommendedProductViewModel
                    {
                        Product = prod,
                        CategoryName = categories.GetValueOrDefault(prod.CategoryId, "Uncategorized"),
                        Reason = hit.Reason,
                        Score = hit.Score,
                        Source = hit.Source
                    });
                }
            }
        }

        // 5. MongoDB Same-Category Fallback if no graph recommendations exist yet (or fewer than limit)
        if (recommended.Count < limit)
        {
            var currentProduct = await _productRepository.GetByIdAsync(productId, ct);
            if (currentProduct is not null)
            {
                var fallbackProducts = await _productRepository.GetByCategoryAsync(
                    currentProduct.CategoryId,
                    excludeProductId: productId,
                    limit: limit + recommended.Count,
                    ct);

                var existingIds = recommended.Select(r => r.Product.Id).ToHashSet(StringComparer.Ordinal);
                var catName = categories.GetValueOrDefault(currentProduct.CategoryId, "Same Category");

                foreach (var prod in fallbackProducts)
                {
                    if (recommended.Count >= limit)
                    {
                        break;
                    }

                    if (existingIds.Add(prod.Id))
                    {
                        recommended.Add(new RecommendedProductViewModel
                        {
                            Product = prod,
                            CategoryName = catName,
                            Reason = $"More in {catName}",
                            Score = 0,
                            Source = "MongoDB Fallback"
                        });
                    }
                }
            }
        }

        return recommended;
    }

    private static async Task<List<GraphRecommendationHit>> RunRecommendationQueryAsync(
        IAsyncSession session,
        string cypher,
        object parameters)
    {
        return await session.ExecuteReadAsync(async tx =>
        {
            var cursor = await tx.RunAsync(cypher, parameters);
            var records = await cursor.ToListAsync();
            return records.Select(r => new GraphRecommendationHit
            {
                ProductId = r["productId"].As<string>(),
                Score = r["score"].As<long>(),
                Reason = r["reason"].As<string>(),
                Source = "Neo4j Graph"
            }).ToList();
        });
    }

    private static void AppendUniqueHits(
        List<GraphRecommendationHit> target,
        HashSet<string> seenIds,
        List<GraphRecommendationHit> candidates,
        int limit)
    {
        foreach (var hit in candidates)
        {
            if (target.Count >= limit)
            {
                break;
            }

            if (!string.IsNullOrWhiteSpace(hit.ProductId) && seenIds.Add(hit.ProductId))
            {
                target.Add(hit);
            }
        }
    }

    private static string OneLine(string cypher) =>
        string.Join(' ', cypher.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()));
}
