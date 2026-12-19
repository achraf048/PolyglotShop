using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace PolyglotShop.Models.Mongo;

/// <summary>
/// 1-to-1 relationship with User (enforced by a unique index on UserId).
/// </summary>
public class Cart
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("items")]
    public List<CartItem> Items { get; set; } = new();

    [BsonIgnore]
    public decimal TotalAmount => Items.Sum(i => i.UnitPrice * i.Quantity);

    [BsonIgnore]
    public int TotalItemCount => Items.Sum(i => i.Quantity);
}

/// <summary>
/// Embedded document inside Cart.
/// </summary>
public class CartItem
{
    [BsonElement("productId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string ProductId { get; set; } = string.Empty;

    [BsonElement("productName")]
    public string ProductName { get; set; } = string.Empty;

    [BsonElement("unitPrice")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal UnitPrice { get; set; }

    [BsonElement("quantity")]
    public int Quantity { get; set; }

    [BsonIgnore]
    public decimal LineTotal => UnitPrice * Quantity;
}
