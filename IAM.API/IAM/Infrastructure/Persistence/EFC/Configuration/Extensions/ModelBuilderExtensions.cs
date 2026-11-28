using Microsoft.EntityFrameworkCore;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;

namespace OsitoPolar.IAM.Service.Infrastructure.Persistence.EFC.Configuration.Extensions;

public static class ModelBuilderExtensions
{
    public static void ApplyIamConfiguration(this ModelBuilder builder)
    {
        // IAM Context
        
        builder.Entity<User>().HasKey(u => u.Id);
        builder.Entity<User>().Property(u => u.Id).IsRequired().ValueGeneratedOnAdd();
        builder.Entity<User>().Property(u => u.Username).IsRequired();
        builder.Entity<User>().Property(u => u.PasswordHash).IsRequired();
        builder.Entity<User>().Property(u => u.RegistrationSessionId).HasMaxLength(255);
        builder.Entity<User>().HasIndex(u => u.RegistrationSessionId).IsUnique().HasDatabaseName("ux_users_registration_session");
    }
}