namespace JobPortal.Application;

public sealed record CandidateApplicationInput(int JobId,int ResumeId,string? CoverLetter);
public sealed record ApplicationReceipt(int ApplicationId,int JobId,int ResumeId,string Status,DateTime AppliedAt);
public sealed record CandidateApplicationItem(int ApplicationId,int JobId,int ResumeId,string JobTitle,
    string CompanyName,string Status,DateTime AppliedAt);
public sealed record ApplicationSubmission(int Status,ApplicationReceipt? Value=null,string? Code=null,
    string? Error=null,WorkflowMail? Confirmation=null);

public interface ICandidateApplications
{
    Task<ApplicationSubmission> SubmitAsync(int userId,CandidateApplicationInput input,CancellationToken ct);
    Task<PageResult<CandidateApplicationItem>> ListAsync(int userId,PageRequest page,CancellationToken ct);
}
