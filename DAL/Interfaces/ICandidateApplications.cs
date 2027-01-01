using JobPortal.Model;

namespace JobPortal.DAL;

public interface ICandidateApplications
{
    Task<ApplicationSubmission> SubmitAsync(int userId,CandidateApplicationInput input,CancellationToken ct);
    Task<PageResult<CandidateApplicationItem>> ListAsync(int userId,PageRequest page,CancellationToken ct);
}
