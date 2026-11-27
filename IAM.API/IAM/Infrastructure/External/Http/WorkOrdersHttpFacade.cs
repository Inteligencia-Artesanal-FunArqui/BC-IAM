using System.Text.Json;

namespace OsitoPolar.IAM.Service.Infrastructure.External.Http;

public class WorkOrdersHttpFacade(HttpClient httpClient, ILogger<WorkOrdersHttpFacade> logger) : IWorkOrdersHttpFacade
{
    private sealed record TechnicianResponse(int Id, string Name, int CompanyId);

    public async Task<(int technicianId, int companyId, string name)?> GetTechnicianByUserId(int userId)
    {
        try
        {
            var response = await httpClient.GetAsync($"/api/v1/technicians/by-user/{userId}");
            if (!response.IsSuccessStatusCode) return null; // 404 = not a technician
            var technician = JsonSerializer.Deserialize<TechnicianResponse>(await response.Content.ReadAsStringAsync(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return technician == null ? null : (technician.Id, technician.CompanyId, technician.Name);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[IAM->WorkOrders] technician lookup failed for user {UserId}", userId);
            return null; // a lookup failure must never block sign-in
        }
    }
}
