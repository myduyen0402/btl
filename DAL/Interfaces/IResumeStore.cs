using JobPortal.Model;

namespace JobPortal.DAL;

public interface IResumeStore
{
    Task<ResumeWrite> AddAsync(int userId, NewResume resume, CancellationToken ct);
    Task<ResumeRow?> FindOwnedAsync(int userId, int id, CancellationToken ct);
    Task<IReadOnlyList<ResumeRow>> ListOwnedAsync(int userId, CancellationToken ct);
    Task<ResumeChange> RenameAsync(int userId, int id, string displayName, CancellationToken ct);
    Task<ResumeChange> SetDefaultAsync(int userId, int id, CancellationToken ct);
    Task<ResumeChange> SoftDeleteAsync(int userId, int id, CancellationToken ct);
}
