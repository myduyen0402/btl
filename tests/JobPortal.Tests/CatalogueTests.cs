using ClosedXML.Excel;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Json;

namespace JobPortal.Tests;

public sealed class CatalogueTests
{
    private sealed class RecordingCache : IDistributedCache
    {
        private readonly Dictionary<string,byte[]> values = new();
        public bool FailRead, FailWrite, FailRemove;
        public int Reads, Writes, Removes;
        public DistributedCacheEntryOptions? LastOptions;
        public byte[]? Get(string key) { Reads++; return FailRead ? throw new TimeoutException() : values.GetValueOrDefault(key); }
        public Task<byte[]?> GetAsync(string key,CancellationToken token=default) => Task.FromResult(Get(key));
        public void Set(string key,byte[] value,DistributedCacheEntryOptions options)
        { Writes++; if(FailWrite)throw new TimeoutException(); values[key]=value; LastOptions=options; }
        public Task SetAsync(string key,byte[] value,DistributedCacheEntryOptions options,CancellationToken token=default)
        { Set(key,value,options);return Task.CompletedTask; }
        public void Refresh(string key) { }
        public Task RefreshAsync(string key,CancellationToken token=default) => Task.CompletedTask;
        public void Remove(string key) { Removes++;if(FailRemove)throw new TimeoutException();values.Remove(key); }
        public Task RemoveAsync(string key,CancellationToken token=default){Remove(key);return Task.CompletedTask;}
    }
    private sealed class RecordingStore : ICatalogueStore
    {
        public int Reads {get;private set;}
        public VacanciesCatalogue Current {get;set;} = new([new(1,"IT")],[new(2,"C#")]);
        public Task<VacanciesCatalogue> ActiveAsync(CancellationToken ct){Reads++;return Task.FromResult(Current);}
        public Task<IReadOnlyList<CatalogueItem>> ListAsync(string kind,CancellationToken ct)=>throw new InvalidOperationException("Should require authorization.");
        public Task<WorkflowResult<CatalogueItem>> ChangeAsync(string kind,int actor,int? id,string? name,bool retire,CancellationToken ct)
            =>throw new InvalidOperationException("Should require authorization.");
        public Task<WorkflowResult<SkillImportResult>> ImportSkillsAsync(int actor,IReadOnlyList<SkillImportInput> rows,bool preview,CancellationToken ct)
            =>throw new InvalidOperationException("Should require authorization.");
    }
    private static CatalogueCache Service(IDistributedCache? cache)=>new(cache,NullLogger<CatalogueCache>.Instance,"test:catalogue");

    [Fact]
    public void WorkbookTemplateUsesTextNameColumnAndMixedRowsAreNotEvaluated()
    {
        using var template = new MemoryStream(SkillWorkbook.Template());
        using var document = new XLWorkbook(template);
        var sheet = document.Worksheet(1);
        Assert.Equal("Name",sheet.Cell("A1").GetString());
        sheet.Cell("A2").Value = " C# ";
        sheet.Cell("A3").Value = "Kỹ năng tiếng Việt";
        sheet.Cell("A4").FormulaA1 = "1+1";
        // Deliberately leave row 5 blank between data rows.
        sheet.Cell("A6").Value = new string('a',101);
        sheet.Cell("A7").Value = 123;
        sheet.Cell("A8").Value = "HTML/CSS";
        sheet.Cell("A9").Value = "c#";
        using var stream = new MemoryStream();
        document.SaveAs(stream); stream.Position=0;
        var rows = SkillWorkbook.Read(stream);
        Assert.Equal(8,rows.Count);
        Assert.Equal("C#",rows[0].Name);
        Assert.Equal("Kỹ năng tiếng Việt",rows[1].Name);
        Assert.Contains("công thức",rows[2].Error!);
        Assert.Contains("Thiếu",rows[3].Error!);
        Assert.NotNull(rows[4].Error);
        Assert.NotNull(rows[5].Error);
        Assert.Equal("HTML/CSS",rows[6].Name);
        Assert.Equal("c#",rows[7].Name);
    }

    [Fact]
    public void WorkbookRejectsWrongHeaderOrMultipleColumns()
    {
        using var workbook = new XLWorkbook(); var sheet=workbook.AddWorksheet("Skills");
        sheet.Cell(1,1).Value="Invalid"; sheet.Cell(2,1).Value="C#"; using var stream = new MemoryStream();
        workbook.SaveAs(stream);stream.Position=0;
        Assert.Throws<InvalidDataException>(()=>SkillWorkbook.Read(stream));
        sheet.Cell(1,1).Value="Name";sheet.Cell(1,2).Value="Other";
        using var second = new MemoryStream();workbook.SaveAs(second);second.Position=0;
        Assert.Throws<InvalidDataException>(()=>SkillWorkbook.Read(second));
    }

    [Fact]
    public async Task CacheMissHitThenSuccessfulCommitInvalidatesOnlyOwnKey()
    {
        var cache = new RecordingCache();var service=Service(cache);var store=new RecordingStore();
        var first = await service.ReadAsync(store.ActiveAsync,default);
        Assert.Equal("C#",Assert.Single(first.Skills).Name);
        Assert.Equal("C#",Assert.Single((await service.ReadAsync(store.ActiveAsync,default)).Skills).Name);
        Assert.Equal(1,store.Reads); Assert.Equal(1,cache.Writes);
        Assert.Equal(TimeSpan.FromMinutes(2),cache.LastOptions!.AbsoluteExpirationRelativeToNow);
        cache.Set("unrelated",new byte[]{42},new());
        var mutation = await service.MutateAsync(()=>
        {
            // Cache still contains old value until repository reports a successful commit.
            Assert.NotNull(cache.Get("test:catalogue"));
            store.Current=new([new(1,"IT")],[new(2,"C#"),new(3,"CI/CD")]);
            return Task.FromResult(new WorkflowResult<CatalogueItem>(201,new(3,"CI/CD",true)));
        },r=>r.Status==201,default);
        Assert.Equal(201,mutation.Status);
        Assert.Null(cache.Get("test:catalogue"));
        Assert.Equal(new byte[]{42},cache.Get("unrelated"));
        Assert.Equal(2,(await service.ReadAsync(store.ActiveAsync,default)).Skills.Count);
        Assert.Equal(2,store.Reads);
        var rejected = await service.MutateAsync(()=>Task.FromResult(new WorkflowResult<CatalogueItem>(409,Error:"duplicate")),
            r=>r.Status==201,default);
        Assert.Equal(409,rejected.Status);Assert.Equal(1,cache.Removes);
    }

    [Fact]
    public async Task CacheOutageAndInvalidationFailureReturnSqlAndKeepCommittedResponse()
    {
        var cache=new RecordingCache();var store=new RecordingStore();var service=Service(cache);
        cache.FailRead=true;
        Assert.Single((await service.ReadAsync(store.ActiveAsync,default)).Skills);
        cache.FailRead=false;cache.FailWrite=true;
        Assert.Single((await service.ReadAsync(store.ActiveAsync,default)).Skills);
        cache.FailWrite=false;
        await service.ReadAsync(store.ActiveAsync,default); // warm stale value
        cache.FailRemove=true;
        var saved=await service.MutateAsync(()=>
        {
            store.Current=new([new(1,"IT")],[]);
            return Task.FromResult(new WorkflowResult<CatalogueItem>(200,new(2,"C#",false)));
        },r=>r.Status==200,default);
        Assert.Equal(200,saved.Status);
        Assert.Empty((await service.ReadAsync(store.ActiveAsync,default)).Skills);
        var sqlOnly=Service(null);var before=store.Reads;
        await sqlOnly.ReadAsync(store.ActiveAsync,default);await sqlOnly.ReadAsync(store.ActiveAsync,default);
        Assert.Equal(before+2,store.Reads);
    }

    [Fact]
    public async Task PublicCatalogueReturnsOnlyChoicesAndAdminPathsRequireAuth()
    {
        var store = new RecordingStore();
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:Redis","");
            b.ConfigureServices(s=>
            {
                s.RemoveAll<ICatalogueStore>(); s.AddSingleton<ICatalogueStore>(store);
                s.RemoveAll<CatalogueCache>(); s.AddSingleton(Service(null));
            });
        });
        using var client=host.CreateClient();
        var publicResult=await client.GetFromJsonAsync<VacanciesCatalogue>("/api/jobs/catalogue");
        Assert.Equal("IT",Assert.Single(publicResult!.Categories).Name);
        Assert.Equal("C#",Assert.Single(publicResult.Skills).Name);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/recruiting/catalogue")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/admin/catalogue/skills")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/admin/catalogue/skills",new{name="X"})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/admin/catalogue/skills/template")).StatusCode);
        using var swagger=await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK,swagger.StatusCode);
        Assert.Contains("/api/admin/catalogue/skills/import",await swagger.Content.ReadAsStringAsync());
    }
}

