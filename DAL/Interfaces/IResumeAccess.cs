using JobPortal.Model;

namespace JobPortal.DAL;

public interface IResumeAccess
{
    Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct);
}
