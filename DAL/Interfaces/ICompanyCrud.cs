using JobPortal.Model;

namespace JobPortal.DAL;

public interface ICompanyCrud
{
    Task<PageResult<Company>> ListAsync(CompanySearch search, CancellationToken ct);
    Task<Company?> GetAsync(int id, CancellationToken ct);
    Task<Company?> WriteAsync(int? id, CompanyWrite values, int actor, CancellationToken ct);
    Task<bool> RemoveAsync(int id, int actor, CancellationToken ct);
}
