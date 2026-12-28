using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Data;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

[Authorize(Roles = UserRoles.Admin)]
public class AdminController : Controller
{
    private readonly MongoDbContext _mongoContext;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IProductRepository _productRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IUserRepository _userRepository;
    private readonly IOrderService _orderService;
    private readonly IGraphSyncService _graphSyncService;

    public AdminController(
        MongoDbContext mongoContext,
        ICategoryRepository categoryRepository,
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        IUserRepository userRepository,
        IOrderService orderService,
        IGraphSyncService graphSyncService)
    {
        _mongoContext = mongoContext;
        _categoryRepository = categoryRepository;
        _productRepository = productRepository;
        _orderRepository = orderRepository;
        _userRepository = userRepository;
        _orderService = orderService;
        _graphSyncService = graphSyncService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? range,
        string? status,
        string? categoryId,
        CancellationToken ct)
    {
        var selectedRange = string.IsNullOrWhiteSpace(range) ? "all" : range.Trim().ToLowerInvariant();
        if (selectedRange is not ("all" or "7d" or "30d" or "90d"))
        {
            selectedRange = "all";
        }

        var selectedStatus = string.IsNullOrWhiteSpace(status) ? "all" : status.Trim();
        var selectedCategoryId = string.IsNullOrWhiteSpace(categoryId) ? "all" : categoryId.Trim();

        var mongoStats = await _mongoContext.GetStatsAsync(ct);
        var graphStats = await _graphSyncService.GetGraphStatsAsync(ct);
        var allCategories = await _categoryRepository.GetAllAsync(ct);
        var allProducts = await _productRepository.GetAllAsync(activeOnly: false, ct);
        var allOrders = await _orderRepository.GetAllAsync(ct);

        var categoryById = allCategories.ToDictionary(c => c.Id, c => c.Name);
        var productById = allProducts.ToDictionary(p => p.Id);

        // Apply date range filter to orders
        var nowUtc = DateTime.UtcNow;
        IEnumerable<Order> ordersQuery = allOrders;
        if (selectedRange == "7d")
        {
            ordersQuery = ordersQuery.Where(o => o.OrderDate >= nowUtc.AddDays(-7));
        }
        else if (selectedRange == "30d")
        {
            ordersQuery = ordersQuery.Where(o => o.OrderDate >= nowUtc.AddDays(-30));
        }
        else if (selectedRange == "90d")
        {
            ordersQuery = ordersQuery.Where(o => o.OrderDate >= nowUtc.AddDays(-90));
        }

        // Apply category filter to orders (orders containing at least one item in that category)
        if (!selectedCategoryId.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            ordersQuery = ordersQuery.Where(o => o.Items.Any(i =>
                productById.TryGetValue(i.ProductId, out var prod) &&
                prod.CategoryId == selectedCategoryId));
        }

        var rangeAndCategoryOrders = ordersQuery.ToList();

        // Status breakdown reflects active range & category before status narrowing
        var statusOrder = new[] { OrderStatuses.Paid, OrderStatuses.Shipped, OrderStatuses.Pending, OrderStatuses.Cancelled };
        var statusBreakdown = statusOrder
            .Select(st => new DashboardStatusMetric
            {
                Status = st,
                Count = rangeAndCategoryOrders.Count(o => o.Status.Equals(st, StringComparison.OrdinalIgnoreCase)),
                Revenue = rangeAndCategoryOrders
                    .Where(o => o.Status.Equals(st, StringComparison.OrdinalIgnoreCase))
                    .Sum(o => o.TotalAmount)
            })
            .ToList();

        // Apply status filter
        var filteredOrders = selectedStatus.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? rangeAndCategoryOrders
            : rangeAndCategoryOrders
                .Where(o => o.Status.Equals(selectedStatus, StringComparison.OrdinalIgnoreCase))
                .ToList();

        // Filter products by category if selected
        var filteredProducts = selectedCategoryId.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? allProducts
            : allProducts.Where(p => p.CategoryId == selectedCategoryId).ToList();

        // Compute KPIs (excluding cancelled orders from revenue unless user explicitly filtered to Cancelled)
        var revenueOrders = selectedStatus.Equals(OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)
            ? filteredOrders
            : filteredOrders.Where(o => !o.Status.Equals(OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)).ToList();

        decimal GetOrderScopedAmount(Order order)
        {
            if (selectedCategoryId.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                return order.TotalAmount;
            }

            return order.Items
                .Where(i => productById.TryGetValue(i.ProductId, out var prod) && prod.CategoryId == selectedCategoryId)
                .Sum(i => i.UnitPrice * i.Quantity);
        }

        var totalRevenue = revenueOrders.Sum(GetOrderScopedAmount);
        var avgOrderValue = revenueOrders.Count > 0 ? totalRevenue / revenueOrders.Count : 0m;
        var totalUnitsSold = revenueOrders
            .SelectMany(o => o.Items)
            .Where(i => selectedCategoryId.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                        (productById.TryGetValue(i.ProductId, out var prod) && prod.CategoryId == selectedCategoryId))
            .Sum(i => i.Quantity);

        // Revenue & orders trend grouped by date
        var revenueTrend = filteredOrders
            .GroupBy(o => o.OrderDate.Date)
            .OrderBy(g => g.Key)
            .Select(g => new DashboardTrendPoint
            {
                Label = g.Key.ToString("MMM dd"),
                Orders = g.Count(),
                Revenue = g
                    .Where(o => selectedStatus.Equals(OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) ||
                                !o.Status.Equals(OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                    .Sum(GetOrderScopedAmount)
            })
            .ToList();

        // Category performance & stock metrics
        var revenueByCat = new Dictionary<string, decimal>();
        var unitsByCat = new Dictionary<string, int>();
        foreach (var order in revenueOrders)
        {
            foreach (var item in order.Items)
            {
                if (productById.TryGetValue(item.ProductId, out var prod))
                {
                    revenueByCat[prod.CategoryId] = revenueByCat.GetValueOrDefault(prod.CategoryId) + (item.UnitPrice * item.Quantity);
                    unitsByCat[prod.CategoryId] = unitsByCat.GetValueOrDefault(prod.CategoryId) + item.Quantity;
                }
            }
        }

        var categoryMetrics = allCategories
            .Where(c => selectedCategoryId.Equals("all", StringComparison.OrdinalIgnoreCase) || c.Id == selectedCategoryId)
            .Select(c =>
            {
                var catProducts = allProducts.Where(p => p.CategoryId == c.Id).ToList();
                return new DashboardCategoryMetric
                {
                    CategoryName = c.Name,
                    Revenue = revenueByCat.GetValueOrDefault(c.Id),
                    UnitsSold = unitsByCat.GetValueOrDefault(c.Id),
                    StockUnits = catProducts.Sum(p => p.Stock),
                    ProductCount = catProducts.Count
                };
            })
            .OrderByDescending(m => m.Revenue)
            .ThenByDescending(m => m.StockUnits)
            .ToList();

        var recentOrders = filteredOrders.OrderByDescending(o => o.OrderDate).Take(6).ToList();
        var users = (await _userRepository.GetByIdsAsync(recentOrders.Select(o => o.UserId), ct))
            .ToDictionary(u => u.Id);

        var lowStock = filteredProducts
            .Where(p => p.Stock <= 15)
            .OrderBy(p => p.Stock)
            .Take(6)
            .ToList();

        var vm = new AdminDashboardViewModel
        {
            MongoStats = mongoStats,
            GraphStats = graphStats,
            Categories = allCategories,
            SelectedRange = selectedRange,
            SelectedStatus = selectedStatus,
            SelectedCategoryId = selectedCategoryId,
            TotalRevenue = totalRevenue,
            AverageOrderValue = avgOrderValue,
            FilteredOrdersCount = filteredOrders.Count,
            FulfilledOrdersCount = filteredOrders.Count(o =>
                o.Status.Equals(OrderStatuses.Paid, StringComparison.OrdinalIgnoreCase) ||
                o.Status.Equals(OrderStatuses.Shipped, StringComparison.OrdinalIgnoreCase)),
            PendingOrdersCount = filteredOrders.Count(o => o.Status.Equals(OrderStatuses.Pending, StringComparison.OrdinalIgnoreCase)),
            CancelledOrdersCount = filteredOrders.Count(o => o.Status.Equals(OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)),
            FilteredProductsCount = filteredProducts.Count,
            ActiveProductsCount = filteredProducts.Count(p => p.IsActive),
            TotalStockUnits = filteredProducts.Sum(p => p.Stock),
            LowStockCount = filteredProducts.Count(p => p.Stock > 0 && p.Stock <= 15),
            OutOfStockCount = filteredProducts.Count(p => p.Stock == 0),
            TotalUnitsSold = totalUnitsSold,
            RevenueTrend = revenueTrend,
            CategoryMetrics = categoryMetrics,
            StatusBreakdown = statusBreakdown,
            LowStockProducts = lowStock,
            RecentOrders = recentOrders.Select(o =>
            {
                users.TryGetValue(o.UserId, out var u);
                return new AdminOrderRowViewModel
                {
                    Order = o,
                    CustomerName = u?.FullName ?? "Unknown",
                    CustomerEmail = u?.Email ?? string.Empty
                };
            }).ToList()
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TriggerFullSync(CancellationToken ct)
    {
        await _graphSyncService.FullSyncFromMongoAsync(resetOrderDerivedEdges: true, ct);
        TempData["Success"] = "Catalog and recommendation data refreshed.";
        return RedirectToAction(nameof(Index));
    }

    // ==================== CATEGORIES CRUD ====================

    [HttpGet]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        var categories = await _categoryRepository.GetAllAsync(ct);
        return View(categories);
    }

    [HttpGet]
    public IActionResult CreateCategory() => View("CategoryForm", new CategoryFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(CategoryFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("CategoryForm", model);
        }

        var category = await _categoryRepository.CreateAsync(new Category
        {
            Name = model.Name.Trim(),
            Description = model.Description.Trim()
        }, ct);

        await _graphSyncService.SyncCategoryAsync(category, ct);
        TempData["Success"] = $"Category '{category.Name}' created.";
        return RedirectToAction(nameof(Categories));
    }

    [HttpGet]
    public async Task<IActionResult> EditCategory(string id, CancellationToken ct)
    {
        var category = await _categoryRepository.GetByIdAsync(id, ct);
        if (category is null)
        {
            return NotFound();
        }

        return View("CategoryForm", new CategoryFormViewModel
        {
            Id = category.Id,
            Name = category.Name,
            Description = category.Description
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(CategoryFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Id))
        {
            return View("CategoryForm", model);
        }

        var existing = await _categoryRepository.GetByIdAsync(model.Id, ct);
        if (existing is null)
        {
            return NotFound();
        }

        existing.Name = model.Name.Trim();
        existing.Description = model.Description.Trim();
        await _categoryRepository.UpdateAsync(existing, ct);
        await _graphSyncService.SyncCategoryAsync(existing, ct);

        TempData["Success"] = $"Category '{existing.Name}' updated.";
        return RedirectToAction(nameof(Categories));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCategory(string id, CancellationToken ct)
    {
        var productsInCat = await _productRepository.SearchAsync(null, id, activeOnly: false, ct);
        if (productsInCat.Count > 0)
        {
            TempData["Error"] = $"Cannot delete category while {productsInCat.Count} product(s) still reference it.";
            return RedirectToAction(nameof(Categories));
        }

        await _categoryRepository.DeleteAsync(id, ct);
        await _graphSyncService.DeleteCategoryAsync(id, ct);
        TempData["Success"] = "Category deleted.";
        return RedirectToAction(nameof(Categories));
    }

    // ==================== PRODUCTS CRUD ====================

    [HttpGet]
    public async Task<IActionResult> Products(CancellationToken ct)
    {
        var products = await _productRepository.GetAllAsync(activeOnly: false, ct);
        var categories = (await _categoryRepository.GetAllAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        ViewBag.CategoryNames = categories;
        return View(products);
    }

    [HttpGet]
    public async Task<IActionResult> CreateProduct(CancellationToken ct)
    {
        var categories = await _categoryRepository.GetAllAsync(ct);
        return View("ProductForm", new ProductFormViewModel
        {
            Categories = categories,
            ImageUrl = "/images/products/default.svg",
            IsActive = true
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateProduct(ProductFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            model.Categories = await _categoryRepository.GetAllAsync(ct);
            return View("ProductForm", model);
        }

        var product = await _productRepository.CreateAsync(new Product
        {
            Name = model.Name.Trim(),
            Description = model.Description.Trim(),
            Price = model.Price,
            Stock = model.Stock,
            CategoryId = model.CategoryId,
            ImageUrl = string.IsNullOrWhiteSpace(model.ImageUrl) ? "/images/products/default.svg" : model.ImageUrl.Trim(),
            IsActive = model.IsActive
        }, ct);

        var category = await _categoryRepository.GetByIdAsync(product.CategoryId, ct);
        await _graphSyncService.SyncProductAsync(product, category, ct);

        TempData["Success"] = $"Product '{product.Name}' created.";
        return RedirectToAction(nameof(Products));
    }

    [HttpGet]
    public async Task<IActionResult> EditProduct(string id, CancellationToken ct)
    {
        var product = await _productRepository.GetByIdAsync(id, ct);
        if (product is null)
        {
            return NotFound();
        }

        var categories = await _categoryRepository.GetAllAsync(ct);
        return View("ProductForm", new ProductFormViewModel
        {
            Id = product.Id,
            Name = product.Name,
            Description = product.Description,
            Price = product.Price,
            Stock = product.Stock,
            CategoryId = product.CategoryId,
            ImageUrl = product.ImageUrl,
            IsActive = product.IsActive,
            Categories = categories
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProduct(ProductFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Id))
        {
            model.Categories = await _categoryRepository.GetAllAsync(ct);
            return View("ProductForm", model);
        }

        var existing = await _productRepository.GetByIdAsync(model.Id, ct);
        if (existing is null)
        {
            return NotFound();
        }

        existing.Name = model.Name.Trim();
        existing.Description = model.Description.Trim();
        existing.Price = model.Price;
        existing.Stock = model.Stock;
        existing.CategoryId = model.CategoryId;
        existing.ImageUrl = string.IsNullOrWhiteSpace(model.ImageUrl) ? "/images/products/default.svg" : model.ImageUrl.Trim();
        existing.IsActive = model.IsActive;

        await _productRepository.UpdateAsync(existing, ct);
        var category = await _categoryRepository.GetByIdAsync(existing.CategoryId, ct);
        await _graphSyncService.SyncProductAsync(existing, category, ct);

        TempData["Success"] = $"Product '{existing.Name}' updated.";
        return RedirectToAction(nameof(Products));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProduct(string id, CancellationToken ct)
    {
        await _productRepository.DeleteAsync(id, ct);
        await _graphSyncService.DeleteProductAsync(id, ct);
        TempData["Success"] = "Product deleted.";
        return RedirectToAction(nameof(Products));
    }

    // ==================== ORDERS MANAGEMENT ====================

    [HttpGet]
    public async Task<IActionResult> Orders(CancellationToken ct)
    {
        var orders = await _orderRepository.GetAllAsync(ct);
        var users = (await _userRepository.GetByIdsAsync(orders.Select(o => o.UserId), ct))
            .ToDictionary(u => u.Id);

        var vm = new AdminOrdersViewModel
        {
            Orders = orders.Select(o =>
            {
                users.TryGetValue(o.UserId, out var u);
                return new AdminOrderRowViewModel
                {
                    Order = o,
                    CustomerName = u?.FullName ?? "Unknown",
                    CustomerEmail = u?.Email ?? string.Empty
                };
            }).ToList()
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateOrderStatus(string orderId, string status, CancellationToken ct)
    {
        var updated = await _orderService.UpdateOrderStatusAsync(orderId, status, ct);
        TempData[updated ? "Success" : "Error"] = updated
            ? $"Order status updated to '{status}'."
            : "Could not update order status.";

        return RedirectToAction(nameof(Orders));
    }
}
