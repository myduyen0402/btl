using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class PublicJobDetailsService(IPublicJobDetails store,TimeProvider clock)
{
    public Task<PublicJobDetail?> FindAsync(int jobId,JobDetailViewer viewer,CancellationToken ct)
        =>store.FindAsync(jobId,DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime),viewer,ct);
}
public sealed class ReadinessService(SqlReadiness probe)
{
    public Task CheckAsync(CancellationToken ct)=>probe.CheckAsync(ct);
}
