using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Human360.Infrastructure.Persistence;

/// <summary>
/// DESIGN TIME ONLY: used by <c>dotnet ef migrations add</c>, never by the running app.
/// The connection string is a dummy; EF generates migrations from the model without connecting.
/// </summary>
public sealed class Human360DbContextFactory : IDesignTimeDbContextFactory<Human360DbContext>
{
    public Human360DbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<Human360DbContext>()
            .UseNpgsql("Host=localhost;Database=human360;Username=postgres")
            .Options;
        return new Human360DbContext(options);
    }
}
