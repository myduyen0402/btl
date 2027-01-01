using JobPortal.Model;

namespace JobPortal.DAL;

public interface IApplicantProfiles
{
    Task<ApplicantProfile?> OwnAsync(int userId,CancellationToken ct);
    Task<WorkflowResult<ApplicantProfile>> SaveAsync(int userId,ApplicantProfileEdit input,DateOnly today,CancellationToken ct);
    Task<ApplicantProfile?> RecruiterViewAsync(int companyId,int applicantId,CancellationToken ct);
}
