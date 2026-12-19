using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Services.Interfaces;

namespace PolyglotShop.ViewComponents;

public class CartBadgeViewComponent : ViewComponent
{
    private readonly ICartService _cartService;

    public CartBadgeViewComponent(ICartService cartService)
    {
        _cartService = cartService;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Content(string.Empty);
        }

        var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Content(string.Empty);
        }

        var count = await _cartService.GetCartItemCountAsync(userId);
        return View(count);
    }
}
