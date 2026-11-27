using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OsitoPolar.IAM.Service.Infrastructure.Persistence.EFC.Configuration;

/// <summary>Used only by "dotnet ef" (no DB connection is made to scaffold migrations).</summary>
public class IAMDbContextFactory : IDesignTimeDbContextFactory<IAMDbContext>
{
    public IAMDbContext CreateDbContext(string[] args)
    {
        var conn = Environment.GetEnvironmentVariable("DESIGN_TIME_CONNECTION")
                   ?? "Server=localhost;Database=design;User=design;Password=design";
        var b = new DbContextOptionsBuilder<IAMDbContext>();
        b.UseMySQL(conn);
        return new IAMDbContext(b.Options);
    }
}
