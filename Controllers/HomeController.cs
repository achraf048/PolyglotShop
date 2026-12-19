using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

public class HomeController : Controller
{
    private readonly IProductRepository _productRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IUserRepository _userRepository;
    private readonly IGraphSyncService _graphSyncService;
    private readonly IRecommendationService _recommendationService;

    public HomeController(
        IProductRepository productRepository,
        ICategoryRepository categoryRepository,
        IUserRepository userRepository,
        IGraphSyncService graphSyncService,
        IRecommendationService recommendationService)
    {
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _userRepository = userRepository;
        _graphSyncService = graphSyncService;
        _recommendationService = recommendationService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? query,
        string? categoryId,
        decimal? minPrice,
        decimal? maxPrice,
        string? sortBy,
        bool inStockOnly = false,
        int page = 1,
        CancellationToken ct = default)
    {
        const int pageSize = 12;
        var normalizedSort = string.IsNullOrWhiteSpace(sortBy) ? "name" : sortBy.Trim();
        var categories = await _categoryRepository.GetAllAsync(ct);
        var categoryMap = categories.ToDictionary(c => c.Id, c => c.Name);
        var (products, totalCount) = await _productRepository.SearchPagedAsync(
            query,
            categoryId,
            page: page,
            pageSize: pageSize,
            activeOnly: true,
            minPrice: minPrice,
            maxPrice: maxPrice,
            sortBy: normalizedSort,
            inStockOnly: inStockOnly,
            ct);

        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)pageSize);
        var safePage = Math.Clamp(page, 1, totalPages);

        var vm = new CatalogViewModel
        {
            SearchQuery = query,
            SelectedCategoryId = categoryId,
            MinPrice = minPrice,
            MaxPrice = maxPrice,
            SortBy = normalizedSort,
            InStockOnly = inStockOnly,
            Categories = categories,
            CurrentPage = safePage,
            PageSize = pageSize,
            TotalCount = totalCount,
            Products = products.Select(p => new ProductCardViewModel
            {
                Product = p,
                CategoryName = categoryMap.GetValueOrDefault(p.CategoryId, "Uncategorized")
            }).ToList()
        };

        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Details(string id, CancellationToken ct)
    {
        var product = await _productRepository.GetByIdAsync(id, ct);
        if (product is null || !product.IsActive)
        {
            return NotFound();
        }

        var category = await _categoryRepository.GetByIdAsync(product.CategoryId, ct);
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        // Track VIEWED relationship in Neo4j for logged-in users
        if (!string.IsNullOrWhiteSpace(currentUserId))
        {
            var user = await _userRepository.GetByIdAsync(currentUserId, ct);
            if (user is not null)
            {
                await _graphSyncService.RecordProductViewAsync(user, product, ct);
            }
        }

        // Fetch Neo4j graph recommendations hydrated with MongoDB product documents
        var recommendations = await _recommendationService.GetRecommendationsForProductAsync(
            product.Id,
            currentUserId,
            limit: 4,
            ct);

        var vm = new ProductDetailsViewModel
        {
            Product = product,
            CategoryName = category?.Name ?? "Uncategorized",
            Recommendations = recommendations
        };

        return View(vm);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();
}
