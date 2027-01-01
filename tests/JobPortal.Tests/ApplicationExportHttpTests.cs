using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPortal.Tests;

public sealed class ApplicationExportHttpTests
{
    private sealed class Store:IApplicationExports
    {
        public Guid Id=Guid.NewGuid();
        public int Count=5000;
        public int Direct,Queued,Completed,Denied;
        public byte[]? Bytes;
        public int ProbeLimit;
        public Task<ApplicationExportRows?> ReadRowsAsync(int actor,string role,int jobId,int? scopeCompanyId,int limit,CancellationToken ct)
        {
            ProbeLimit=limit;
            if(actor!=42 || role!="Recruiter" || jobId!=9)
                return Task.FromResult<ApplicationExportRows?>(null);
            var rows=Enumerable.Range(1,Math.Min(Count,limit))
                .Select(i=>new ExportApplicant(i,"Giả lập",$"test{i}@example.test","00123","SQL",new DateTime(2026,12,28,17,0,0),"Applied")).ToArray();
            return Task.FromResult<ApplicationExportRows?>(new(7,rows));
        }
        public Task<bool> RecordImmediateAsync(int actor,string role,int jobId,int scopeCompanyId,int count,CancellationToken ct)
        {Assert.Equal(5000,count);Direct++;return Task.FromResult(true);}
        private ApplicationExportStatus Item()=>new(Id,9,Bytes is null?"Queued":"Ready",DateTime.UtcNow,null,Bytes is null?null:Count);
        public Task<ApplicationExportStatus?> EnqueueAsync(int actor,string role,int jobId,int scopeCompanyId,CancellationToken ct)
        {Queued++;return Task.FromResult<ApplicationExportStatus?>(Item());}
        public Task<IReadOnlyList<ApplicationExportStatus>> ListAsync(int actor,string role,CancellationToken ct)
            =>Task.FromResult<IReadOnlyList<ApplicationExportStatus>>(actor==42?[Item()]:[]);
        public Task<ApplicationExportStatus?> StatusAsync(int actor,string role,Guid exportId,CancellationToken ct)
            =>Task.FromResult<ApplicationExportStatus?>(actor==42&&exportId==Id?Item():null);
        public Task<ApplicationExportDownload?> DownloadAsync(int actor,string role,Guid exportId,CancellationToken ct)
            =>Task.FromResult<ApplicationExportDownload?>(actor==42&&exportId==Id?new(9,Item().Status,Bytes):null);
        public Task<ApplicationExportClaim?> ClaimAsync(CancellationToken ct)=>Task.FromResult<ApplicationExportClaim?>(null);
        public Task<bool> CompleteAsync(ApplicationExportClaim claim,int rowCount,byte[] content,CancellationToken ct)
        {Completed++;Assert.Equal(Count,rowCount);Bytes=content;return Task.FromResult(true);}
        public Task FailAsync(ApplicationExportClaim claim,bool denied,CancellationToken ct)
        {if(denied)Denied++;return Task.CompletedTask;}
    }
    private sealed class FixtureAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if(!Request.Headers.TryGetValue("X-Test-User",out var user))return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",user.ToString()),new Claim(ClaimTypes.Role,Request.Headers["X-Test-Role"].ToString())],Scheme.Name)),Scheme.Name)));
        }
    }
    [Fact]
    public async Task ThresholdAndPrivateQueueHttpContract()
    {
        var store=new Store();
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>{
            b.UseEnvironment("Development");
            b.ConfigureServices(s=>{
                s.RemoveAll<IApplicationExports>();s.AddSingleton<IApplicationExports>(store);
                s.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions,FixtureAuth>("Fixture",_=>{});
            });
        });
        HttpClient Client(int? id=null,string role="Recruiter")
        {
            var c=host.CreateClient();
            if(id is not null){c.DefaultRequestHeaders.Add("X-Test-User",id.ToString());c.DefaultRequestHeaders.Add("X-Test-Role",role);}
            return c;
        }
        using var owner=Client(42);using var other=Client(43);using var guest=Client();using var candidate=Client(44,"Candidate");
        const string route="/api/recruiter/jobs/9/applications/export";
        Assert.Equal(HttpStatusCode.Unauthorized,(await guest.PostAsync(route,null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await candidate.PostAsync(route,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsync(route,null)).StatusCode);
        using var immediate=await owner.PostAsync(route,null);
        Assert.Equal(HttpStatusCode.OK,immediate.StatusCode);
        Assert.Equal(1,store.Direct);Assert.Equal(0,store.Queued);Assert.Equal(5001,store.ProbeLimit);
        Assert.Equal("attachment",immediate.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(immediate.Headers.CacheControl?.NoStore);
        using(var book=new XLWorkbook(new MemoryStream(await immediate.Content.ReadAsByteArrayAsync())))
            Assert.Equal(5001,book.Worksheet(1).LastRowUsed()!.RowNumber());
        store.Count=5001;
        using var pending=await owner.PostAsync(route,null);
        Assert.Equal(HttpStatusCode.Accepted,pending.StatusCode);
        Assert.Equal(1,store.Queued);Assert.Equal(1,store.Direct);
        var entry=await pending.Content.ReadFromJsonAsync<ApplicationExportStatus>();
        Assert.NotNull(entry);Assert.Equal(store.Id,entry.ExportId);
        Assert.Equal("Queued",entry.Status);
        string status=$"/api/recruiter/applications/exports/{store.Id}";
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(status)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(status+"/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(status+"/download")).StatusCode);
        var worker=new JobPortal.BLL.ApplicationExportWorker(store,Microsoft.Extensions.Logging.Abstractions.NullLogger<JobPortal.BLL.ApplicationExportWorker>.Instance,new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await worker.ProcessAsync(new(store.Id,9,42,"Recruiter",7,Guid.NewGuid()),CancellationToken.None);
        Assert.Equal(1,store.Completed);Assert.Equal(int.MaxValue,store.ProbeLimit);
        using var result=await owner.GetAsync(status+"/download");
        Assert.Equal(HttpStatusCode.OK,result.StatusCode);
        using(var book=new XLWorkbook(new MemoryStream(await result.Content.ReadAsByteArrayAsync())))
            Assert.Equal(5002,book.Worksheet(1).LastRowUsed()!.RowNumber());
        await worker.ProcessAsync(new(Guid.NewGuid(),9,43,"Recruiter",7,Guid.NewGuid()),CancellationToken.None);
        Assert.Equal(1,store.Denied);Assert.Equal(1,store.Completed);
    }
}
