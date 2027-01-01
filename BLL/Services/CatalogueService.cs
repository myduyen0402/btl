using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class CatalogueService(ICatalogueStore store,CatalogueCache cache)
{
    public static bool ValidKind(string kind)=>kind is "skills" or "categories";
    public Task<VacanciesCatalogue> ActiveAsync(CancellationToken ct)=>cache.ReadAsync(store.ActiveAsync,ct);
    public Task<IReadOnlyList<CatalogueItem>> ListAsync(string kind,CancellationToken ct)=>store.ListAsync(kind,ct);
    public Task<WorkflowResult<CatalogueItem>> ChangeAsync(string kind,int actor,int? id,string? name,bool retire,CancellationToken ct)
        =>cache.MutateAsync(()=>store.ChangeAsync(kind,actor,id,name,retire,ct),r=>r.Status is 200 or 201,ct);
    public async Task<WorkflowResult<SkillImportResult>> ImportSkillsAsync(int actor,Stream file,bool preview,CancellationToken ct)
    {
        IReadOnlyList<SkillImportInput> rows;
        try
        {
            using var buffer=new MemoryStream();
            await file.CopyToAsync(buffer,ct);buffer.Position=0;
            rows=SkillWorkbook.Read(buffer);
        }
        catch(InvalidDataException ex){return new(400,Error:ex.Message);}
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException))
        {return new(400,Error:"Không đọc được file Excel hợp lệ.");}
        return preview?await store.ImportSkillsAsync(actor,rows,true,ct):
            await cache.MutateAsync(()=>store.ImportSkillsAsync(actor,rows,false,ct),
                r=>r.Status==200&&r.Value?.Rows.Any(x=>x.Status=="created")==true,ct);
    }
}
