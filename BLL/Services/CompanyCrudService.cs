using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class CompanyCrudService(ICompanyCrud store)
{
    public async Task<WorkflowResult<PageResult<Company>>> ListAsync(CompanySearch search,CancellationToken ct)
    {
        if(search.Status is not (null or "Active" or "Pending" or "Rejected" or "Locked") ||
            search.Order is not ("newest" or "name" or "name-desc"))
            return new(400,Error:"Invalid filter or sort.");
        return new(200,await store.ListAsync(search,ct));
    }
    public Task<Company?> GetAsync(int id,CancellationToken ct)=>store.GetAsync(id,ct);
    public Task<Company?> WriteAsync(int? id,CompanyWrite values,int actor,CancellationToken ct)
        =>store.WriteAsync(id,values with {Name=values.Name.Trim()},actor,ct);
    public Task<bool> RemoveAsync(int id,int actor,CancellationToken ct)=>store.RemoveAsync(id,actor,ct);
}
