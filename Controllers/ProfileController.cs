using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

[Authorize]
public class ProfileController : Controller
{
    private readonly IUserRepository _userRepository;
    private readonly ICartRepository _cartRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IGraphSyncService _graphSyncService;
    private readonly ILogger<ProfileController> _logger;

    public ProfileController(
        IUserRepository userRepository,
        ICartRepository cartRepository,
        IOrderRepository orderRepository,
        IGraphSyncService graphSyncService,
        ILogger<ProfileController> logger)
    {
        _userRepository = userRepository;
        _cartRepository = cartRepository;
        _orderRepository = orderRepository;
        _graphSyncService = graphSyncService;
        _logger = logger;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var user = await _userRepository.GetByIdAsync(CurrentUserId, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        var orders = await _orderRepository.GetByUserIdAsync(user.Id, ct);
        var cart = await _cartRepository.GetByUserIdAsync(user.Id, ct);

        var vm = new ProfileViewModel
        {
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role,
            CreatedAt = user.CreatedAt,
            OrderCount = orders.Count,
            CartItemCount = cart?.TotalItemCount ?? 0
        };

        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(CancellationToken ct)
    {
        var user = await _userRepository.GetByIdAsync(CurrentUserId, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        return View(new EditProfileViewModel
        {
            FullName = user.FullName,
            Email = user.Email
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditProfileViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userRepository.GetByIdAsync(CurrentUserId, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        var normalizedEmail = model.Email.Trim().ToLowerInvariant();
        if (!string.Equals(user.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase))
        {
            var conflict = await _userRepository.GetByEmailAsync(normalizedEmail, ct);
            if (conflict is not null && !string.Equals(conflict.Id, user.Id, StringComparison.Ordinal))
            {
                ModelState.AddModelError(nameof(model.Email), "An account with this email address already exists.");
                return View(model);
            }
        }

        user.FullName = model.FullName.Trim();
        user.Email = normalizedEmail;

        await _userRepository.UpdateAsync(user, ct);
        await _graphSyncService.SyncUserAsync(user, ct);
        await RefreshAuthCookieAsync(user);

        _logger.LogInformation("[Profile] Updated profile for User {UserId} ({Email}).", user.Id, user.Email);
        TempData["Success"] = "Your profile has been updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userRepository.GetByIdAsync(CurrentUserId, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        if (!BCrypt.Net.BCrypt.Verify(model.CurrentPassword, user.PasswordHash))
        {
            ModelState.AddModelError(nameof(model.CurrentPassword), "Current password is incorrect.");
            return View(model);
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.NewPassword);
        await _userRepository.UpdateAsync(user, ct);

        _logger.LogInformation("[Profile] Password changed for User {UserId} ({Email}).", user.Id, user.Email);
        TempData["Success"] = "Your password has been updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Delete() => RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        var user = await _userRepository.GetByIdAsync(CurrentUserId, ct);
        if (user is not null)
        {
            await _cartRepository.DeleteByUserIdAsync(user.Id, ct);
            await _userRepository.DeleteAsync(user.Id, ct);
            await _graphSyncService.DeleteUserAsync(user.Id, ct);

            _logger.LogInformation("[Profile] Permanently deleted account for User {UserId} ({Email}).", user.Id, user.Email);
        }

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Info"] = "Your account has been permanently deleted.";
        return RedirectToAction("Index", "Home");
    }

    private async Task RefreshAuthCookieAsync(User user)
    {
        var authResult = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var isPersistent = authResult.Properties?.IsPersistent ?? false;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = isPersistent,
                ExpiresUtc = isPersistent ? DateTimeOffset.UtcNow.AddDays(7) : DateTimeOffset.UtcNow.AddHours(8)
            });
    }
}
