using System.Net.Mime;
using OsitoPolar.IAM.Service.Infrastructure.Pipeline.Middleware.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Annotations;

namespace OsitoPolar.IAM.Service.Interfaces.REST;

public class SocialLink
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

/// <summary>Public company contact data, configured through the "Contact" section (env Contact__Email, ...).</summary>
public class ContactSettings
{
    public string Company { get; set; } = "CoolFreeze";
    public string Product { get; set; } = "OsitoPolar";
    public string Email { get; set; } = "contacto@coolfreeze.com";
    public string Phone { get; set; } = "+51 987 654 321";
    public string Address { get; set; } = "Av. La Marina 123, Lima, Perú";
    public string Hours { get; set; } = "Lun-Vie 9:00-18:00, Sáb 9:00-13:00";
    public List<SocialLink> Social { get; set; } = new();
}

[ApiController]
[Route("api/v1/contact")]
[Produces(MediaTypeNames.Application.Json)]
[SwaggerTag("Public contact information")]
public class ContactController(IOptions<ContactSettings> settings) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet]
    [SwaggerOperation(Summary = "Get company contact information", OperationId = "GetContact")]
    public IActionResult GetContact() => Ok(settings.Value);
}
