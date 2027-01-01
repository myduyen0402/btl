using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class RecruiterApplicationsService(IRecruiterApplications store)
{
    public Task<PageResult<RecruiterApplicationRow>?> ListAsync(int actor,int jobId,RecruiterApplicationFilter filter,CancellationToken ct)
    {
        if(!filter.IsValid)throw new ArgumentException("Invalid applicant filter.",nameof(filter));
        return store.ListAsync(actor,jobId,filter,ct);
    }
    public Task<RecruiterApplicationDetail?> DetailAsync(int actor,int jobId,int applicationId,CancellationToken ct)
        =>store.DetailAsync(actor,jobId,applicationId,ct);
}
