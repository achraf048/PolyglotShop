using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PolyglotShop.ViewModels;

namespace PolyglotShop.Controllers;

public class ErrorController : Controller
{
    private readonly ILogger<ErrorController> _logger;

    public ErrorController(ILogger<ErrorController> logger)
    {
        _logger = logger;
    }

    [Route("Error/{statusCode:int}")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult StatusCodeHandler(int statusCode)
    {
        var reExecute = HttpContext.Features.Get<IStatusCodeReExecuteFeature>();
        var exceptionFeature = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        var originalPath = exceptionFeature?.Path
            ?? (reExecute is not null ? $"{reExecute.OriginalPath}{reExecute.OriginalQueryString}" : HttpContext.Request.Path.Value);
        var userEmail = User.FindFirstValue(ClaimTypes.Email) ?? "anonymous";
        var requestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;

        if (statusCode >= 500)
        {
            _logger.LogError(
                exceptionFeature?.Error,
                "[HTTP {StatusCode}] Unhandled server error on Path='{Path}' | User='{User}' | RequestId='{RequestId}'.",
                statusCode, originalPath ?? "unknown", userEmail, requestId);
        }
        else if (statusCode == 403)
        {
            _logger.LogWarning(
                "[HTTP 403] Access denied on Path='{Path}' | User='{User}' | Role='{Role}' | RequestId='{RequestId}'.",
                originalPath ?? "unknown", userEmail, User.FindFirstValue(ClaimTypes.Role) ?? "none", requestId);
        }
        else if (statusCode == 404)
        {
            _logger.LogWarning(
                "[HTTP 404] Resource not found on Path='{Path}' | User='{User}' | RequestId='{RequestId}'.",
                originalPath ?? "unknown", userEmail, requestId);
        }
        else
        {
            _logger.LogWarning(
                "[HTTP {StatusCode}] Client error on Path='{Path}' | User='{User}' | RequestId='{RequestId}'.",
                statusCode, originalPath ?? "unknown", userEmail, requestId);
        }

        Response.StatusCode = statusCode;

        var vm = statusCode switch
        {
            403 => new ErrorViewModel
            {
                StatusCode = 403,
                BadgeText = "403 Access Denied",
                BadgeCssClass = "t-pill-amber",
                IconClass = "bi-shield-lock-fill",
                Title = "You don't have permission to view this page",
                Message = "This area requires elevated privileges (such as the Admin role) or ownership of the requested resource. You can return safely to the storefront or sign in with an authorized account.",
                OriginalPath = originalPath,
                RequestId = requestId
            },
            404 => new ErrorViewModel
            {
                StatusCode = 404,
                BadgeText = "404 Not Found",
                BadgeCssClass = "t-pill-indigo",
                IconClass = "bi-compass-fill",
                Title = "We couldn't find what you're looking for",
                Message = "The page, product ID, or order reference you requested does not exist or is no longer available in the catalog.",
                OriginalPath = originalPath,
                RequestId = requestId
            },
            _ => new ErrorViewModel
            {
                StatusCode = statusCode >= 400 ? statusCode : 500,
                BadgeText = $"{(statusCode >= 400 ? statusCode : 500)} Server Error",
                BadgeCssClass = "t-pill-rose",
                IconClass = "bi-exclamation-octagon-fill",
                Title = "Something went wrong on our side",
                Message = "An unexpected error occurred while processing your request. Technical details have been logged privately to the server audit log without exposing sensitive diagnostics.",
                OriginalPath = originalPath,
                RequestId = requestId
            }
        };

        return View("StatusCode", vm);
    }

    [Route("Error")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Index() => StatusCodeHandler(500);
}
