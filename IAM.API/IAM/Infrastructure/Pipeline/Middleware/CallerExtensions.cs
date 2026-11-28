using Microsoft.AspNetCore.Mvc;
using OsitoPolar.IAM.Service.Domain.Model.Aggregates;

namespace OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware;

/// <summary>Helpers to read the authenticated caller set by the authorization middleware.</summary>
public static class CallerExtensions
{
    public static User? GetCaller(this HttpContext context) => context.Items["User"] as User;

    public static string GetCallerRole(this HttpContext context) => context.Items["Role"] as string ?? string.Empty;

    public static bool IsAdmin(this HttpContext context) => context.GetCallerRole() == "admin";

    public static IActionResult Forbidden(string detail) =>
        new ObjectResult(new ProblemDetails { Status = 403, Title = "Forbidden", Detail = detail }) { StatusCode = 403 };

    public static IActionResult Unauthorized() =>
        new ObjectResult(new ProblemDetails { Status = 401, Title = "Unauthorized" }) { StatusCode = 401 };
}
