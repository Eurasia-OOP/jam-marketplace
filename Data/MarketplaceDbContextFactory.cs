using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SushiMarketplace.Api.Data;

public sealed class MarketplaceDbContextFactory : IDesignTimeDbContextFactory<MarketplaceDbContext>
{
    public MarketplaceDbContext CreateDbContext(string[] args)
    {
        var connectionString = DatabaseBootstrap.ResolveConnectionString(
            Environment.GetEnvironmentVariable("ConnectionStrings__Marketplace"));
        var options = new DbContextOptionsBuilder<MarketplaceDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new MarketplaceDbContext(options);
    }
}
