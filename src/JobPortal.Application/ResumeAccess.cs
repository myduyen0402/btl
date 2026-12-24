namespace JobPortal.Application;

public enum ResumeAccessKind { Candidate, RecruiterApplication, Admin }

// The returned stream is already authorized and audited. MVC owns it after transfer.
public sealed record ResumeDownload(Stream Content,string ContentType,string DownloadName);
public interface IResumeAccess
{
    Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct);
}
