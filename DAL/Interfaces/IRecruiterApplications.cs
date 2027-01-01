using JobPortal.Model;

namespace JobPortal.DAL;

public interface IRecruiterApplications
{
    Task<PageResult<RecruiterApplicationRow>?> ListAsync(int actor,int jobId,RecruiterApplicationFilter filter,CancellationToken ct);
    Task<RecruiterApplicationDetail?> DetailAsync(int actor,int jobId,int applicationId,CancellationToken ct);
}
