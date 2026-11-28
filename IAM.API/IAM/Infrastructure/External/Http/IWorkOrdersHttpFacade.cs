namespace OsitoPolar.IAM.Service.Infrastructure.External.Http;

/// <summary>Asks the WorkOrders service which technician (if any) is linked to an IAM user.</summary>
public interface IWorkOrdersHttpFacade
{
    Task<(int technicianId, int companyId, string name)?> GetTechnicianByUserId(int userId);
}
