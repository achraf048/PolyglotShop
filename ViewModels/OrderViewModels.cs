using PolyglotShop.Models.Mongo;

namespace PolyglotShop.ViewModels;

public class OrderHistoryViewModel
{
    public List<Order> Orders { get; set; } = new();
}

public class OrderDetailViewModel
{
    public Order Order { get; set; } = new();
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
}
