namespace OsitoPolar.IAM.Service.Interfaces.REST.Resources;

/// <summary>
/// Frontend sign-up payload. Registration here is paid, so the plan fields are needed to start the checkout;
/// without them the endpoint explains what is missing instead of creating a half account.
/// </summary>
public record SignUpResource(string Username, string Password, int? PlanId = null, string? UserType = null,
    string? SuccessUrl = null, string? CancelUrl = null);
