using Microsoft.EntityFrameworkCore;
using SushiMarketplace.Api.Domain;

namespace SushiMarketplace.Api.Data;

public static class DatabaseBootstrap
{
    public const string DefaultConnectionString =
        "Host=localhost;Port=5433;Database=marketplace;Username=marketplace;Password=marketplace";

    public static string ResolveConnectionString(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? DefaultConnectionString : configured;

    public static async Task MigrateAndSeedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketplaceDbContext>();
        await db.Database.MigrateAsync();

        if (!await db.Products.AnyAsync())
        {
            db.Products.AddRange(
                new Product { Id = Guid.Parse("11111111-1111-4111-8111-111111111111"), Name = "Salmon Roll", Price = 12.50m },
                new Product { Id = Guid.Parse("22222222-2222-4222-8222-222222222222"), Name = "Tuna Nigiri", Price = 8.00m },
                new Product { Id = Guid.Parse("33333333-3333-4333-8333-333333333333"), Name = "Avocado Maki", Price = 7.25m });
            await db.SaveChangesAsync();
        }
    }
}
