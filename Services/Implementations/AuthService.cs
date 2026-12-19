using PolyglotShop.Models.Mongo;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Interfaces;

namespace PolyglotShop.Services.Implementations;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly ICartRepository _cartRepository;
    private readonly IGraphSyncService _graphSyncService;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IUserRepository userRepository,
        ICartRepository cartRepository,
        IGraphSyncService graphSyncService,
        ILogger<AuthService> logger)
    {
        _userRepository = userRepository;
        _cartRepository = cartRepository;
        _graphSyncService = graphSyncService;
        _logger = logger;
    }

    public async Task<AuthResult> AuthenticateAsync(string email, string password, CancellationToken ct = default)
    {
        var user = await _userRepository.GetByEmailAsync(email, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
        {
            _logger.LogWarning("[Auth] Failed login attempt for email '{Email}'.", email);
            return new AuthResult(false, null, "Invalid email or password.");
        }

        _logger.LogInformation("[Auth] Authenticated user '{Email}' (Role={Role}).", user.Email, user.Role);
        return new AuthResult(true, user, null);
    }

    public async Task<AuthResult> RegisterCustomerAsync(
        string fullName,
        string email,
        string password,
        CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var existing = await _userRepository.GetByEmailAsync(normalizedEmail, ct);
        if (existing is not null)
        {
            return new AuthResult(false, null, "An account with this email already exists.");
        }

        var user = new User
        {
            FullName = fullName.Trim(),
            Email = normalizedEmail,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            Role = UserRoles.Customer,
            CreatedAt = DateTime.UtcNow
        };

        await _userRepository.CreateAsync(user, ct);
        // Ensure 1-to-1 Cart document exists immediately for the new user
        await _cartRepository.GetOrCreateByUserIdAsync(user.Id, ct);
        // Automatically sync User node into Neo4j
        await _graphSyncService.SyncUserAsync(user, ct);

        _logger.LogInformation("[Auth] Registered new Customer '{Email}' ({UserId}) with 1-to-1 Cart and Neo4j node.", user.Email, user.Id);
        return new AuthResult(true, user, null);
    }
}
