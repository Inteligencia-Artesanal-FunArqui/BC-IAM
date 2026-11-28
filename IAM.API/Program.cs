using OsitoPolar.Shared.Resilience;
using OsitoPolar.Shared.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using OsitoPolar.IAM.Service.Domain.Repositories;
using OsitoPolar.IAM.Service.Domain.Services;
using OsitoPolar.IAM.Service.Application.Internal.CommandServices;
using OsitoPolar.IAM.Service.Application.Internal.QueryServices;
using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Infrastructure.Persistence.EFC.Configuration;
using OsitoPolar.IAM.Service.Infrastructure.Persistence.EFC.Repositories;
using OsitoPolar.IAM.Service.Infrastructure.Hashing.BCrypt.Services;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Services;
using OsitoPolar.IAM.Service.Infrastructure.Tokens.JWT.Configuration;
using OsitoPolar.IAM.Service.Infrastructure.Security;
using OsitoPolar.IAM.Service.Infrastructure.External.Http;
using OsitoPolar.IAM.Service.Shared.Infrastructure.Interfaces.ASP.Configuration;
using OsitoPolar.IAM.Service.Shared.Domain.Repositories;
using OsitoPolar.IAM.Service.Shared.Infrastructure.Persistence.EFC.Repositories;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using MassTransit;

var builder = WebApplication.CreateBuilder(args);

// ===========================
// CORS Configuration
// ===========================
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAllPolicy",
        policy => policy.AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader()
            .WithExposedHeaders("Retry-After"));
});

// ===========================
// Database Configuration
// ===========================
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("ConnectionStrings__DefaultConnection is not configured (set it via environment).");

if (connectionString != null)
{
    builder.Services.AddDbContext<IAMDbContext>(options =>
    {
        options.UseMySQL(connectionString);
        options.EnableSensitiveDataLogging();
        options.EnableDetailedErrors();
    });

    // Register IAMDbContext as DbContext for generic repository pattern
    builder.Services.AddScoped<DbContext>(provider => provider.GetRequiredService<IAMDbContext>());
}

// ===========================
// JWT Configuration
// ===========================
builder.Services.Configure<TokenSettings>(builder.Configuration.GetSection("TokenSettings"));
if (string.IsNullOrWhiteSpace(builder.Configuration["TokenSettings:Secret"]))
    throw new InvalidOperationException("TokenSettings__Secret is not configured (set it via environment).");

var tokenSettings = builder.Configuration.GetSection("TokenSettings").Get<TokenSettings>();
var secret = tokenSettings?.Secret ?? throw new InvalidOperationException("JWT Secret not configured");

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = false,
        ValidateAudience = false,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        ClockSkew = TimeSpan.Zero
    };
});

// ===========================
// Dependency Injection - Repositories
// ===========================
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// ===========================
// Dependency Injection - Domain Services
// ===========================
builder.Services.AddScoped<IUserCommandService, UserCommandService>();
builder.Services.AddScoped<IUserQueryService, UserQueryService>();

// ===========================
// FASE 2: HTTP Facades for Microservices Communication
// ===========================
// Notifications Service - for sending email/in-app notifications
var notificationsServiceUrl = builder.Configuration["ServiceUrls:NotificationsService"] ?? "http://notifications-service:8080";
builder.Services.AddHttpClient<INotificationsHttpFacade, NotificationsHttpFacade>(client =>
{
    client.BaseAddress = new Uri(notificationsServiceUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
}).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();

// Profiles Service - for creating profiles and checking email existence
var profilesServiceUrl = builder.Configuration["ServiceUrls:ProfilesService"]
    ?? throw new InvalidOperationException("ProfilesService URL not configured");
builder.Services.AddHttpClient<IProfilesHttpFacade, ProfilesHttpFacade>(client =>
{
    client.BaseAddress = new Uri(profilesServiceUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
}).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();

// WorkOrders Service - optional: links an IAM user to a technician (role "technician" in the token)
var workOrdersServiceUrl = builder.Configuration["ServiceUrls:WorkOrdersService"];
if (!string.IsNullOrWhiteSpace(workOrdersServiceUrl))
{
    builder.Services.AddHttpClient<IWorkOrdersHttpFacade, WorkOrdersHttpFacade>(client =>
    {
        client.BaseAddress = new Uri(workOrdersServiceUrl);
        client.Timeout = TimeSpan.FromSeconds(10);
        client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
    }).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();
}
builder.Services.Configure<OsitoPolar.IAM.Service.Interfaces.REST.ContactSettings>(builder.Configuration.GetSection("Contact"));

// Subscriptions Service - for validating subscription plans during registration
var subscriptionsServiceUrl = builder.Configuration["ServiceUrls:SubscriptionsService"]
    ?? throw new InvalidOperationException("SubscriptionsService URL not configured");
builder.Services.AddHttpClient<ISubscriptionsHttpFacade, SubscriptionsHttpFacade>(client =>
{
    client.BaseAddress = new Uri(subscriptionsServiceUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
}).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();

// Equipment Service - for getting equipment statistics in UsersController
var equipmentServiceUrl = builder.Configuration["ServiceUrls:EquipmentService"]
    ?? throw new InvalidOperationException("EquipmentService URL not configured");
builder.Services.AddHttpClient<IEquipmentHttpFacade, EquipmentHttpFacade>(client =>
{
    client.BaseAddress = new Uri(equipmentServiceUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
}).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();

// ServiceRequests Service - for getting service request statistics in UsersController
var serviceRequestsServiceUrl = builder.Configuration["ServiceUrls:ServiceRequestsService"]
    ?? throw new InvalidOperationException("ServiceRequestsService URL not configured");
builder.Services.AddHttpClient<IServiceRequestsHttpFacade, ServiceRequestsHttpFacade>(client =>
{
    client.BaseAddress = new Uri(serviceRequestsServiceUrl);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("User-Agent", "IAM-Service/1.0");
}).AddOsitoResilience().AddHttpMessageHandler<ServiceTokenHandler>();

// ===========================
// MassTransit + RabbitMQ Configuration
// ===========================
builder.Services.AddMassTransit(x =>
{
    // Configure RabbitMQ
    x.UsingRabbitMq((context, cfg) =>
    {
        var rabbitMqHost = builder.Configuration["RabbitMQ:Host"] ?? "localhost";
        var rabbitMqPort = builder.Configuration["RabbitMQ:Port"] ?? "5672";
        var rabbitMqUser = builder.Configuration["RabbitMQ:Username"] ?? "guest";
        var rabbitMqPass = builder.Configuration["RabbitMQ:Password"] is { Length: > 0 } rmqPass ? rmqPass : "guest";

        cfg.Host($"rabbitmq://{rabbitMqHost}:{rabbitMqPort}", h =>
        {
            h.Username(rabbitMqUser);
            h.Password(rabbitMqPass);
        });

        // Configure message retry policy
        cfg.UseMessageRetry(r => r.Incremental(3, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));

        // Auto-configure all consumers
        cfg.ConfigureEndpoints(context);
    });
});

Console.WriteLine("✅ MassTransit + RabbitMQ configured for IAM Service");

// ===========================
// Dependency Injection - Application Services
// ===========================
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IUserRoleResolver, UserRoleResolver>();
builder.Services.AddTransient<ServiceTokenHandler>();
builder.Services.AddScoped<IHashingService, HashingService>();
builder.Services.AddScoped<ITwoFactorService, TwoFactorService>();
builder.Services.AddSingleton(sp => new TwoFactorGuard(
    builder.Configuration.GetSection("TwoFactor").Get<TwoFactorSettings>() ?? new TwoFactorSettings(),
    builder.Configuration["TokenSettings:Secret"]!));
builder.Services.AddScoped<IPaymentProvider, StripePaymentProvider>();
builder.Services.AddScoped<IRegistrationService, RegistrationService>();
builder.Services.AddSingleton(new OsitoPolar.IAM.Service.Infrastructure.Security.RedirectUrlPolicy(new[]
{
    builder.Configuration["Payments:AllowedRedirectOrigins"] ?? "http://localhost:5173"
}));
builder.Services.AddScoped<IRegistrationSessionVerifier, StripeRegistrationSessionVerifier>();
builder.Services.AddScoped<ICompleteRegistrationService, CompleteRegistrationService>();

// ⚠️ IMPORTANT: Facades for communication with other microservices
// These facades will make HTTP calls to other services
// For now they are commented out until we implement HTTP clients
// builder.Services.AddScoped<IProfilesContextFacade, ProfilesHttpFacade>();
// builder.Services.AddScoped<ISubscriptionContextFacade, SubscriptionHttpFacade>();
// builder.Services.AddScoped<INotificationContextFacade, NotificationHttpFacade>();

// ===========================
// Controllers Configuration
// ===========================
builder.Services.AddControllers(options =>
{
    options.Conventions.Add(new KebabCaseRouteNamingConvention());
})
    .AddJsonOptions(o => OsitoPolar.IAM.Service.Shared.Contracts.ApiJson.Configure(o.JsonSerializerOptions));
OsitoPolar.IAM.Service.Shared.Contracts.ApiContractExtensions.AddApiContract(builder.Services);

// ===========================
// Swagger/OpenAPI Configuration
// ===========================
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "OsitoPolar IAM Service API",
        Version = "v1",
        Description = "IAM Microservice - Authentication & Authorization"
    });
    options.EnableAnnotations();

    // JWT Authentication in Swagger
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Please enter JWT with Bearer prefix (e.g., 'Bearer {token}')",
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// ===========================
// Build Application
// ===========================
builder.Services.AddOsitoHealth().AddDbContextReadyCheck<IAMDbContext>();

var app = builder.Build();

// ===========================
// Verify Database Connection on Startup
// ===========================
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var context = services.GetRequiredService<IAMDbContext>();
    try
    {
        if (builder.Configuration.GetValue<bool>("Database:UseMigrations")) context.Database.Migrate(); // baseline first, see SCHEMA-CHANGES.md
        else
        {
            context.Database.EnsureCreated();
            // Databases created by an older model never get new tables/columns from EnsureCreated: add them (additive, idempotent, never throws).
            if (builder.Configuration.GetValue("Database:AutoUpgrade", true))
                OsitoPolar.Shared.Schema.SchemaUpgrader.UpgradeAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaUpgrader")).GetAwaiter().GetResult();
        }
        Console.WriteLine("✅ Database connection successful and schema ensured");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"❌ Database connection failed: {ex.Message}");
    }
}

// ===========================
// Configure HTTP Request Pipeline
// ===========================
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

OsitoPolar.IAM.Service.Shared.Contracts.ApiContractExtensions.UseApiExceptionHandler(app);
app.UseCors("AllowAllPolicy");

// Custom JWT Authorization Middleware - validates tokens and sets HttpContext.Items["User"]
// This is required because UsersController uses custom [Authorize] attribute that checks HttpContext.Items["User"]
app.UseRequestAuthorization();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapOsitoHealth();

Console.WriteLine("🚀 IAM Service running on port 5001");

app.Run();