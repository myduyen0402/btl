using JobPortal.Model;

namespace JobPortal.DAL;

public interface IPublicJobDetails
{
    Task<PublicJobDetail?> FindAsync(int jobId, DateOnly today, JobDetailViewer viewer, CancellationToken ct);
}
