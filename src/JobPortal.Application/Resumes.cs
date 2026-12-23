namespace JobPortal.Application;

public sealed record ResumeRow(int ResumeId, string DisplayName, string OriginalName, string StoredName,
    string ContentType, long SizeBytes);
public sealed record ResumeInfo(int ResumeId, string DisplayName, string OriginalName, long SizeBytes);
public sealed record NewResume(string DisplayName, string OriginalName, string StoredName, long SizeBytes);

public enum ResumeWriteStatus { Saved, NoProfile, LimitReached }
public sealed record ResumeWrite(ResumeWriteStatus Status, ResumeRow? Resume = null);

public interface IResumeStore
{
    Task<ResumeWrite> AddAsync(int userId, NewResume resume, CancellationToken ct);
    Task<ResumeRow?> FindOwnedAsync(int userId, int id, CancellationToken ct);
}

