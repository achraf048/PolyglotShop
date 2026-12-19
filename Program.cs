using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Neo4j.Driver;
using PolyglotShop.Configuration;
using PolyglotShop.Data;
using PolyglotShop.Logging;
using PolyglotShop.Repositories.Implementations;
using PolyglotShop.Repositories.Interfaces;
using PolyglotShop.Services.Implementations;
using PolyglotShop.Services.Interfaces;

var builder = WebApplication.CreateBuilder(args);

// Configure built-in ILogger<T> to write to both Console and local log file (logs/app-sync.log)
var logFilePath = builder.Configuration["SyncLogging:FilePath"] ?? "logs/app-sync.log";
builder.Logging.AddConsole();
builder.Logging.AddProvider(new FileLoggerProvider(logFilePath, LogLevel.Information));

// Strongly-typed database settings
builder.Services.Configure<MongoDbSettings>(
    builder.Configuration.GetSection(MongoDbSettings.SectionName));
builder.Services.Configure<Neo4jSettings>(
    builder.Configuration.GetSection(Neo4jSettings.SectionName));

// Primary Database: MongoDB Client & Context (Singleton per MongoDB .NET Driver best practice)
builder.Services.AddSingleton<IMongoClient>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<MongoDbSettings>>().Value;
    return new MongoClient(settings.ConnectionString);
});
builder.Services.AddSingleton<MongoDbContext>();

// Secondary Database: Neo4j Driver (Singleton per Neo4j .NET Driver best practice)
builder.Services.AddSingleton<IDriver>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<Neo4jSettings>>().Value;
    return GraphDatabase.Driver(
        settings.Uri,
        AuthTokens.Basic(settings.Username, settings.Password));
});

// Repositories (MongoDB Source of Truth)
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
builder.Services.AddScoped<IProductRepository, ProductRepository>();
builder.Services.AddScoped<ICartRepository, CartRepository>();
builder.Services.AddScoped<IOrderRepository, OrderRepository>();

// Domain, Sync, and Graph Recommendation Services
builder.Services.AddScoped<IGraphSyncService, GraphSyncService>();
builder.Services.AddScoped<IRecommendationService, RecommendationService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<DatabaseSeeder>();

// Cookie Authentication backed by MongoDB Users collection
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Error/403";
        options.Cookie.Name = "PolyglotShop.Auth";
        options.Cookie.HttpOnly = true;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });

builder.Services.AddAuthorization();
builder.Services.AddControllersWithViews();

var app = builder.Build();

// Ensure Neo4j driver is disposed cleanly on application shutdown
app.Lifetime.ApplicationStopping.Register(() =>
{
    var driver = app.Services.GetService<IDriver>();
    driver?.Dispose();
});

// Startup Seeding & Automatic MongoDB -> Neo4j Synchronization
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
        await seeder.SeedAndSyncAsync();
    }
    catch (Exception ex)
    {
        logger.LogError(
            ex,
            "[Startup] Database initialization failed. Verify MongoDB and Neo4j containers are running (docker-compose up -d).");
    }
}

app.UseExceptionHandler("/Error/500");
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Error/{0}");

app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
