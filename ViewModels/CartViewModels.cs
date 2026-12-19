using PolyglotShop.Models.Mongo;

namespace PolyglotShop.ViewModels;

public class CartViewModel
{
    public Cart Cart { get; set; } = new();
    public Dictionary<string, int> AvailableStockByProductId { get; set; } = new();
    public Dictionary<string, string> ImageByProductId { get; set; } = new();
}
