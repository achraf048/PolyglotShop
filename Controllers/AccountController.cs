using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.Models.Mongo;
using PolyglotShop.Services.Interfaces;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

public class AccountController : Controller
{
    private readonly IAuthService _authService;

    public AccountController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            TempData["Info"] = "You are already signed in.";
            return RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel { ReturnUrl = ResolveSafeReturnUrl(returnUrl) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            TempData["Info"] = "You are already signed in.";
            return RedirectToAction("Index", "Home");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await _authService.AuthenticateAsync(model.Email, model.Password, ct);
        if (!result.Succeeded || result.User is null)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Invalid login attempt.");
            return View(model);
        }

        await SignInUserAsync(result.User, model.RememberMe);
        TempData["Success"] = $"Welcome back, {result.User.FullName}!";

        var safeReturnUrl = ResolveSafeReturnUrl(model.ReturnUrl);
        if (!string.IsNullOrWhiteSpace(safeReturnUrl))
        {
            return Redirect(safeReturnUrl);
        }

        return result.User.Role == UserRoles.Admin
            ? RedirectToAction("Index", "Admin")
            : RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            TempData["Info"] = "You are already signed in. Log out first to register a new account.";
            return RedirectToAction("Index", "Home");
        }

        return View(new RegisterViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            TempData["Info"] = "You are already signed in.";
            return RedirectToAction("Index", "Home");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await _authService.RegisterCustomerAsync(model.FullName, model.Email, model.Password, ct);
        if (!result.Succeeded || result.User is null)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Registration failed.");
            return View(model);
        }

        await SignInUserAsync(result.User, rememberMe: false);
        TempData["Success"] = $"Account created! Welcome to PolyglotShop, {result.User.FullName}.";
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Info"] = "You have been signed out.";
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult AccessDenied() => Redirect("/Error/403");

    /// <summary>
    /// Validates ReturnUrl and prevents redirecting with HTTP GET to POST-only mutating endpoints.
    /// </summary>
    private string? ResolveSafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl) || !Url.IsLocalUrl(returnUrl))
        {
            return null;
        }

        var path = returnUrl.Split('?', '#')[0].TrimEnd('/');
        if (string.IsNullOrEmpty(path))
        {
            return "/";
        }

        // Never redirect GET directly to POST-only Cart mutation actions
        if (path.Equals("/Cart/Add", StringComparison.OrdinalIgnoreCase))
        {
            return "/";
        }

        if (path.StartsWith("/Cart/", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/Cart/Index", StringComparison.OrdinalIgnoreCase))
        {
            return "/Cart";
        }

        // Never redirect GET directly to POST-only Order mutation actions
        if (path.StartsWith("/Orders/", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/Orders/Index", StringComparison.OrdinalIgnoreCase) &&
            !path.StartsWith("/Orders/Details", StringComparison.OrdinalIgnoreCase))
        {
            return "/Orders";
        }

        // Never redirect GET directly to POST-only Profile deletion
        if (path.Equals("/Profile/Delete", StringComparison.OrdinalIgnoreCase))
        {
            return "/Profile";
        }

        // Never redirect back into Auth or POST-only Admin mutation endpoints
        if (path.StartsWith("/Account/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/Admin/TriggerFullSync", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/Admin/DeleteProduct", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/Admin/DeleteCategory", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/Admin/UpdateOrderStatus", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return returnUrl;
    }

    private async Task SignInUserAsync(User user, bool rememberMe)
    {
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
                IsPersistent = rememberMe,
                ExpiresUtc = rememberMe ? DateTimeOffset.UtcNow.AddDays(7) : DateTimeOffset.UtcNow.AddHours(8)
            });
    }
}
