using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

[Authorize]
public class OrdersController : Controller
{
    private readonly IOrderRepository _orderRepository;
    private readonly IUserRepository _userRepository;
    private readonly IOrderService _orderService;

    public OrdersController(
        IOrderRepository orderRepository,
        IUserRepository userRepository,
        IOrderService orderService)
    {
        _orderRepository = orderRepository;
        _userRepository = userRepository;
        _orderService = orderService;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (User.IsInRole(UserRoles.Admin))
        {
            return RedirectToAction("Orders", "Admin");
        }

        var orders = await _orderRepository.GetByUserIdAsync(CurrentUserId, ct);
        return View(new OrderHistoryViewModel { Orders = orders });
    }

    [HttpGet]
    public async Task<IActionResult> Details(string id, CancellationToken ct)
    {
        var order = await _orderRepository.GetByIdAsync(id, ct);
        if (order is null)
        {
            return NotFound();
        }

        var isAdmin = User.IsInRole(UserRoles.Admin);
        if (!isAdmin && !string.Equals(order.UserId, CurrentUserId, StringComparison.Ordinal))
        {
            return Forbid();
        }

        var customer = await _userRepository.GetByIdAsync(order.UserId, ct);
        var vm = new OrderDetailViewModel
        {
            Order = order,
            CustomerName = customer?.FullName ?? "Customer",
            CustomerEmail = customer?.Email ?? string.Empty
        };

        return View(vm);
    }

    [HttpGet]
    public IActionResult Cancel() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string id, CancellationToken ct)
    {
        var cancelled = await _orderService.CancelOrderAsync(
            id,
            CurrentUserId,
            User.IsInRole(UserRoles.Admin),
            ct);

        TempData[cancelled ? "Info" : "Error"] = cancelled
            ? "Order has been cancelled and product stock has been restored."
            : "This order cannot be cancelled.";

        return RedirectToAction(nameof(Details), new { id });
    }
}
