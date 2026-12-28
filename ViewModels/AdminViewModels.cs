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

    // Active Filters
    public string SelectedRange { get; set; } = "all";
    public string SelectedStatus { get; set; } = "all";
    public string SelectedCategoryId { get; set; } = "all";
    public List<Category> Categories { get; set; } = new();

    // Executive KPI Metrics (Filtered)
    public decimal TotalRevenue { get; set; }
    public decimal AverageOrderValue { get; set; }
    public int FilteredOrdersCount { get; set; }
    public int FulfilledOrdersCount { get; set; }
    public int PendingOrdersCount { get; set; }
    public int CancelledOrdersCount { get; set; }
    public int FilteredProductsCount { get; set; }
    public int ActiveProductsCount { get; set; }
    public int TotalStockUnits { get; set; }
    public int LowStockCount { get; set; }
    public int OutOfStockCount { get; set; }
    public int TotalUnitsSold { get; set; }

    // Chart Data Series
    public List<DashboardTrendPoint> RevenueTrend { get; set; } = new();
    public List<DashboardCategoryMetric> CategoryMetrics { get; set; } = new();
    public List<DashboardStatusMetric> StatusBreakdown { get; set; } = new();
}

public class DashboardTrendPoint
{
    public string Label { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public int Orders { get; set; }
}

public class DashboardCategoryMetric
{
    public string CategoryName { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public int UnitsSold { get; set; }
    public int StockUnits { get; set; }
    public int ProductCount { get; set; }
}

public class DashboardStatusMetric
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Revenue { get; set; }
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
