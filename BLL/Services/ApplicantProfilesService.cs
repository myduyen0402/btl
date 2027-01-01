using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class ApplicantProfilesService(IApplicantProfiles profiles,TimeProvider clock)
{
    public Task<ApplicantProfile?> OwnAsync(int userId,CancellationToken ct)=>profiles.OwnAsync(userId,ct);
    public Task<ApplicantProfile?> RecruiterViewAsync(int companyId,int applicantId,CancellationToken ct)
        =>profiles.RecruiterViewAsync(companyId,applicantId,ct);
    public Task<WorkflowResult<ApplicantProfile>> SaveAsync(int userId,ApplicantProfileEdit input,CancellationToken ct)
    {
        var today=DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        var normalized=ProfileRules.Normalize(input,today);
        return normalized.Value is null
            ?Task.FromResult(new WorkflowResult<ApplicantProfile>(400,Error:normalized.Error))
            :profiles.SaveAsync(userId,normalized.Value,today,ct);
    }
}
