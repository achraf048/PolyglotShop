using System.ComponentModel.DataAnnotations;
using PolyglotShop.Models.Graph;
using PolyglotShop.Models.Mongo;

namespace PolyglotShop.ViewModels;

public class AdminDashboardViewModel
{
    public MongoStats MongoStats { get; set; } = new();
    public GraphStats GraphStats { get; set; } = new();
    public List<AdminOrderRowViewModel> RecentOrders { get; set; } = new();
    public List<Product> LowStockProducts { get; set; } = new();
}

public class CategoryFormViewModel
{
    public string? Id { get; set; }

    [Required, StringLength(80, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(400)]
    public string Description { get; set; } = string.Empty;
}

public class ProductFormViewModel
{
    public string? Id { get; set; }

    [Required, StringLength(120, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(1000)]
    public string Description { get; set; } = string.Empty;

    [Required, Range(0.01, 100000)]
    public decimal Price { get; set; }

    [Required, Range(0, 100000)]
    public int Stock { get; set; }

    [Required]
    [Display(Name = "Category")]
    public string CategoryId { get; set; } = string.Empty;

    [Display(Name = "Image URL")]
    [StringLength(300)]
    public string ImageUrl { get; set; } = "/images/products/default.svg";

    [Display(Name = "Active (Visible in Storefront)")]
    public bool IsActive { get; set; } = true;

    public List<Category> Categories { get; set; } = new();
}

public class AdminOrderRowViewModel
{
    public Order Order { get; set; } = new();
    public string CustomerName { get; set; } = "Unknown";
    public string CustomerEmail { get; set; } = string.Empty;
}

public class AdminOrdersViewModel
{
    public List<AdminOrderRowViewModel> Orders { get; set; } = new();
}
