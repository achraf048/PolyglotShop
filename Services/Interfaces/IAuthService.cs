using PolyglotShop.Models.Mongo;

namespace PolyglotShop.Services.Interfaces;

public record AuthResult(bool Succeeded, User? User, string? ErrorMessage);

public interface IAuthService
{
    Task<AuthResult> AuthenticateAsync(string email, string password, CancellationToken ct = default);
    Task<AuthResult> RegisterCustomerAsync(string fullName, string email, string password, CancellationToken ct = default);
}
