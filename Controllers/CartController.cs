using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

[Authorize(Roles = UserRoles.Customer)]
public class CartController : Controller
{
    private readonly ICartService _cartService;
    private readonly IOrderService _orderService;
    private readonly IProductRepository _productRepository;

    public CartController(
        ICartService cartService,
        IOrderService orderService,
        IProductRepository productRepository)
    {
        _cartService = cartService;
        _orderService = orderService;
        _productRepository = productRepository;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var cart = await _cartService.GetCartAsync(CurrentUserId, ct);
        var products = await _productRepository.GetByIdsAsync(
            cart.Items.Select(i => i.ProductId),
            activeOnly: false,
            ct);

        var vm = new CartViewModel
        {
            Cart = cart,
            AvailableStockByProductId = products.ToDictionary(p => p.Id, p => p.Stock),
            ImageByProductId = products.ToDictionary(p => p.Id, p => p.ImageUrl)
        };

        return View(vm);
    }

    [HttpGet]
    public IActionResult Add() => RedirectToAction("Index", "Home");

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(string productId, int quantity = 1, string? returnUrl = null, CancellationToken ct = default)
    {
        var result = await _cartService.AddItemAsync(CurrentUserId, productId, quantity, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult UpdateQuantity() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateQuantity(string productId, int quantity, CancellationToken ct)
    {
        var result = await _cartService.UpdateQuantityAsync(CurrentUserId, productId, quantity, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Remove() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(string productId, CancellationToken ct)
    {
        var result = await _cartService.RemoveItemAsync(CurrentUserId, productId, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Clear() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        var result = await _cartService.ClearCartAsync(CurrentUserId, ct);
        TempData[result.Succeeded ? "Info" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Checkout() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(CancellationToken ct)
    {
        var result = await _orderService.CheckoutAsync(CurrentUserId, ct);
        if (!result.Succeeded || result.Order is null)
        {
            TempData["Error"] = result.Message;
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = result.Message;
        return RedirectToAction("Details", "Orders", new { id = result.Order.Id });
    }
}
