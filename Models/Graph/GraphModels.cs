namespace PolyglotShop.Models.Graph;

public sealed record GraphUserNode(string MongoId, string FullName, string Email);

public sealed record GraphCategoryNode(string MongoId, string Name);

public sealed record GraphProductNode(string MongoId, string Name, string CategoryId);

public sealed class GraphRecommendationHit
{
    public string ProductId { get; set; } = string.Empty;
    public long Score { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Source { get; set; } = "Neo4j";
}

public sealed class GraphStats
{
    public bool IsConnected { get; set; }
    public string? ErrorMessage { get; set; }

    public long UserNodes { get; set; }
    public long ProductNodes { get; set; }
    public long CategoryNodes { get; set; }

    public long BelongsToRelationships { get; set; }
    public long PurchasedRelationships { get; set; }
    public long BoughtTogetherRelationships { get; set; }
    public long ViewedRelationships { get; set; }

    public long TotalNodes => UserNodes + ProductNodes + CategoryNodes;
    public long TotalRelationships =>
        BelongsToRelationships + PurchasedRelationships + BoughtTogetherRelationships + ViewedRelationships;
}

public sealed class MongoStats
{
    public bool IsConnected { get; set; }
    public string? ErrorMessage { get; set; }

    public long UsersCount { get; set; }
    public long CategoriesCount { get; set; }
    public long ProductsCount { get; set; }
    public long CartsCount { get; set; }
    public long OrdersCount { get; set; }
}
