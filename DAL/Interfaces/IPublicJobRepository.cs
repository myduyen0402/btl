using JobPortal.Model;

namespace JobPortal.DAL;

public interface IPublicJobRepository
{
    Task<JobPage> SearchAsync(JobSearch filter, DateOnly today, CancellationToken cancellationToken);
}
