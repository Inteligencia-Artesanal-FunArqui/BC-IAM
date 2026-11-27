using OsitoPolar.IAM.Service.Application.Internal.OutboundServices;
using OsitoPolar.IAM.Service.Domain.Model.Queries;
using OsitoPolar.IAM.Service.Domain.Services;

namespace OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware.Components;

/// <summary>
/// Reads the bearer token and, when valid, sets Items["User"] (IAM user) and
/// Items["Role"]. Enforcement is done by the [Authorize] filter on controllers,
/// so [AllowAnonymous] endpoints keep working with or without a token.
/// </summary>
public class RequestAuthorizationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        IUserQueryService userQueryService,
        ITokenService tokenService)
    {
        var path = context.Request.Path.Value?.ToLower() ?? "";
        if (path.Contains("/swagger"))
        {
            await next(context);
            return;
        }

        try
        {
            var authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authHeader.Substring("Bearer ".Length).Trim();
                var principal = await tokenService.ValidateTokenPrincipal(token);
                if (principal != null)
                {
                    var user = await userQueryService.Handle(new GetUserByIdQuery(principal.UserId));
                    if (user != null)
                    {
                        context.Items["User"] = user;
                        context.Items["Role"] = principal.Role;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Middleware] Error in authorization: {ex.GetType().Name}");
        }

        await next(context);
    }
}
