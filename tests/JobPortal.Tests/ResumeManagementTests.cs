using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPortal.Tests;

public sealed class ResumeManagementTests
{
    private const string ContentTypes="""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""";
    private const string MainRels="""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""";
    private const string Document="""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Fictional CV fixture only</w:t></w:r></w:p></w:body></w:document>""";

    internal static byte[] Docx(string? contentTypes=null,string? document=null,string? rels=null,
        string? extraPath=null,string? extraData=null,bool omitDocument=false)
    {
        using var data=new MemoryStream();
        using(var zip=new ZipArchive(data,ZipArchiveMode.Create,leaveOpen:true))
        {
            void Entry(string path,string text)
            {
                using var writer=new StreamWriter(zip.CreateEntry(path,CompressionLevel.Optimal).Open(),new UTF8Encoding(false));
                writer.Write(text);
            }
            Entry("[Content_Types].xml",contentTypes??ContentTypes);Entry("_rels/.rels",rels??MainRels);
            if(!omitDocument)Entry("word/document.xml",document??Document);
            if(extraPath is not null)Entry(extraPath,extraData??"fixture");
        }
        return data.ToArray();
    }
    private static readonly byte[] Pdf="%PDF-1.4\n%%EOF\n"u8.ToArray();
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName {get;set;}="JobPortal";public string EnvironmentName{get;set;}="Development";
        public string WebRootPath{get;set;}=Path.Combine(Path.GetTempPath(),"unused-jobportal-web");
        public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
        public string ContentRootPath{get;set;}=Path.Combine(Path.GetTempPath(),"unused-jobportal-content");
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
    }

    private static string DirectoryName()=>Path.Combine(Path.GetTempPath(),"jobportal-cv-test-"+Guid.NewGuid().ToString("N"));
    private static PrivatePdfStore Store(string path)=>new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string,string?>{{"ResumeStorage:Path",path}}).Build(),new TestEnvironment());

    private static void Cleanup(string path)
    {
        if(!Directory.Exists(path))return;
        // Only our unique, freshly generated fixture directory and regular files; no recursion or unrelated files.
        foreach(var file in Directory.GetFiles(path))
        {
            Assert.StartsWith(path+Path.DirectorySeparatorChar,Path.GetFullPath(file),StringComparison.OrdinalIgnoreCase);
            File.Delete(file);
        }
        Directory.Delete(path);
    }

    [Fact]
    public async Task PdfAndWordContainersKeepSafeKeysAndVerifyPhysicalPresence()
    {
        var path=DirectoryName();var disk=Store(path);
        try
        {
            var pdf=await disk.SaveAsync(new MemoryStream(Pdf),Pdf.Length,default);
            var bytes=Docx(extraPath:"word/_rels/document.xml.rels",extraData:"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"
                    Target="https://example.test/portfolio" TargetMode="External"/>
                </Relationships>
                """);
            var word=await disk.SaveAsync(new MemoryStream(bytes),bytes.Length,".docx",default);
            Assert.Matches("^[a-f0-9]{32}[.]pdf$",pdf!);
            Assert.Matches("^[a-f0-9]{32}[.]docx$",word!);
            Assert.True(disk.Exists(pdf!,Pdf.Length,PrivatePdfStore.PdfContentType));
            Assert.True(disk.Exists(word!,bytes.Length,PrivatePdfStore.DocxContentType));
            Assert.False(disk.Exists(word!,bytes.Length+1,PrivatePdfStore.DocxContentType));
            Assert.False(disk.Exists(word!,bytes.Length,PrivatePdfStore.PdfContentType));
            Assert.False(disk.Exists(Guid.NewGuid().ToString("N")+".docx",bytes.Length,PrivatePdfStore.DocxContentType));
            Assert.Null(disk.Open("../"+Path.GetFileName(word)));
            await using var opened=disk.OpenVerified(word!,bytes.Length,PrivatePdfStore.DocxContentType);
            using var output=new MemoryStream();await opened!.CopyToAsync(output);Assert.Equal(bytes,output.ToArray());
        }
        finally{Cleanup(path);}
    }

    [Fact]
    public async Task RejectsSpoofedTruncatedUnsafeAndExpandedWordFilesWithoutLeavingBytes()
    {
        var path=DirectoryName();var disk=Store(path);
        try
        {
            var good=Docx();
            var fixtures=new[]{
                (Pdf,".docx"),
                (good,".pdf"),
                (good.AsSpan(0,40).ToArray(),".docx"),
                (Docx(omitDocument:true),".docx"),
                (Docx(contentTypes:ContentTypes.Replace("wordprocessingml.document.main+xml","word.document.macroEnabled.main+xml")),".docx"),
                (Docx(extraPath:"../escape.xml",extraData:"<x/>"),".docx"),
                (Docx(extraPath:"word/embeddings/payload.bin"),".docx"),
                (Docx(extraPath:"word/_rels/document.xml.rels",extraData:"""
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="a" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="https://example.test/unsafe" TargetMode="External"/>
                    </Relationships>
                    """),".docx"),
                (Docx(extraPath:"word/_rels/document.xml.rels",extraData:"""
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="a" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="../../outside.xml"/>
                    </Relationships>
                    """),".docx"),
                (Docx(document:"<!DOCTYPE x [<!ENTITY y 'no'>]>"+Document),".docx"),
                (Docx(extraPath:"word/styles.xml",extraData:"<x>"+new string('a',13*1024*1024)+"</x>"),".docx"),
                ("%PDF-1.4 missing tail"u8.ToArray(),".pdf")
            };
            foreach(var (bytes,extension) in fixtures)
                Assert.Null(await disk.SaveAsync(new MemoryStream(bytes),bytes.Length,extension,default));
            Assert.Null(await disk.SaveAsync(new MemoryStream(Pdf),PrivatePdfStore.Limit+1,".pdf",default));
            Assert.Null(await disk.SaveAsync(new MemoryStream(Pdf),Pdf.Length+2,".pdf",default));
            if(Directory.Exists(path))Assert.Empty(Directory.GetFiles(path));
        }
        finally{Cleanup(path);}
    }

    private sealed class FakeStore : IResumeStore
    {
        private readonly List<(int UserId,ResumeRow Row,bool Deleted)> rows=[];
        public Task<ResumeWrite> AddAsync(int userId,NewResume resume,CancellationToken ct)
        {
            var list=rows.Count(x=>x.UserId==userId&&!x.Deleted);
            if(list>=5)return Task.FromResult(new ResumeWrite(ResumeWriteStatus.LimitReached));
            var row=new ResumeRow(rows.Count+1,resume.DisplayName,resume.OriginalName,resume.StoredName,resume.ContentType,
                resume.SizeBytes,list==0,DateTime.UtcNow);
            rows.Add((userId,row,false));return Task.FromResult(new ResumeWrite(ResumeWriteStatus.Saved,row));
        }
        public Task<ResumeRow?> FindOwnedAsync(int userId,int id,CancellationToken ct)=>Task.FromResult(
            rows.Where(x=>x.UserId==userId&&!x.Deleted&&x.Row.ResumeId==id).Select(x=>x.Row).SingleOrDefault());
        public Task<IReadOnlyList<ResumeRow>> ListOwnedAsync(int userId,CancellationToken ct)=>Task.FromResult<IReadOnlyList<ResumeRow>>(
            rows.Where(x=>x.UserId==userId&&!x.Deleted).Select(x=>x.Row).ToArray());
        public Task<ResumeChange> RenameAsync(int userId,int id,string displayName,CancellationToken ct)
            => Change(userId,id,displayName,false,false);
        public Task<ResumeChange> SetDefaultAsync(int userId,int id,CancellationToken ct)=>Change(userId,id,null,true,false);
        public Task<ResumeChange> SoftDeleteAsync(int userId,int id,CancellationToken ct)=>Change(userId,id,null,false,true);
        private Task<ResumeChange> Change(int userId,int id,string? name,bool makeDefault,bool delete)
        {
            var i=rows.FindIndex(x=>x.UserId==userId&&!x.Deleted&&x.Row.ResumeId==id);
            if(i<0)return Task.FromResult(new ResumeChange(ResumeChangeStatus.NotFound));
            if(makeDefault)
                for(var j=0;j<rows.Count;j++)if(rows[j].UserId==userId)rows[j]=(rows[j].UserId,rows[j].Row with{IsDefault=i==j},rows[j].Deleted);
            var row=rows[i].Row with{DisplayName=name??rows[i].Row.DisplayName};
            rows[i]=(userId,row,delete);return Task.FromResult(new ResumeChange(ResumeChangeStatus.Saved,delete?null:row));
        }
        public void AddMissing(int userId)=>rows.Add((userId,new ResumeRow(rows.Count+1,"Missing demo","missing.docx",
            Guid.NewGuid().ToString("N")+".docx",PrivatePdfStore.DocxContentType,100,false,DateTime.UtcNow),false));
    }
    private sealed class FakeAccess(FakeStore store,PrivatePdfStore disk):IResumeAccess
    {
        public async Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct)
        {
            if(kind!=ResumeAccessKind.Candidate)return null;
            var row=await store.FindOwnedAsync(actor,id,ct);
            return row is not null && disk.OpenVerified(row.StoredName,row.SizeBytes,row.ContentType) is {} stream
                ?new ResumeDownload(stream,row.ContentType,row.OriginalName):null;
        }
    }
    private sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if(!Request.Headers.TryGetValue("X-Test-User",out var id))return Task.FromResult(AuthenticateResult.NoResult());
            var role=Request.Headers.TryGetValue("X-Test-Role",out var supplied)?supplied.ToString():"Candidate";
            var identity=new ClaimsIdentity([new Claim("sub",id.ToString()),new Claim(ClaimTypes.Role,role)],Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name)));
        }
    }
    private static WebApplicationFactory<Program> Host(string path,FakeStore store)=>new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
    {
        b.UseEnvironment("Development");b.UseSetting("ResumeStorage:Path",path);
        b.ConfigureServices(s=>
        {
            s.RemoveAll<IResumeStore>();s.AddSingleton<IResumeStore>(store);
            s.RemoveAll<IResumeAccess>();s.AddScoped<IResumeAccess>(sp=>new FakeAccess(store,sp.GetRequiredService<PrivatePdfStore>()));
            s.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions,FixtureAuthentication>("Fixture",_=>{});
        });
    });
    private static async Task<HttpResponseMessage> Upload(HttpClient client,byte[] data,string fileName,string? display=null)
    {
        using var form=new MultipartFormDataContent();var bytes=new ByteArrayContent(data);
        bytes.Headers.ContentType=new MediaTypeHeaderValue("text/plain"); // deliberately untrustworthy
        form.Add(bytes,"file",fileName);if(display is not null)form.Add(new StringContent(display),"displayName");
        return await client.PostAsync("/api/candidate/resumes",form);
    }
    [Fact]
    public async Task HttpOwnerListDownloadRenameDefaultDeleteAndMissingFilesArePrivate()
    {
        var path=DirectoryName();var store=new FakeStore();
        using var host=Host(path,store);
        using var guest=host.CreateClient();using var owner=host.CreateClient();using var other=host.CreateClient();
        owner.DefaultRequestHeaders.Add("X-Test-User","42");other.DefaultRequestHeaders.Add("X-Test-User","43");
        const string route="/api/candidate/resumes";
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized,(await guest.GetAsync(route)).StatusCode);
            other.DefaultRequestHeaders.Add("X-Test-Role","Recruiter");
            Assert.Equal(HttpStatusCode.Forbidden,(await other.GetAsync(route)).StatusCode);
            other.DefaultRequestHeaders.Remove("X-Test-Role");
            var bytes=Docx();
            using var created=await Upload(owner,bytes,"../Fictional CV.DOCX","My resume");
            Assert.True(created.StatusCode==HttpStatusCode.Created,await created.Content.ReadAsStringAsync());
            var info=(await created.Content.ReadFromJsonAsync<ResumeInfo>())!;
            Assert.Equal("Fictional CV.docx",info.OriginalName);Assert.Equal("My resume",info.DisplayName);
            Assert.True(info.HasFile);Assert.True(info.IsDefault);Assert.Equal(PrivatePdfStore.DocxContentType,info.ContentType);
            var url=route+"/"+info.ResumeId;
            store.AddMissing(42);
            using var listed=await owner.GetAsync(route);
            var body=await listed.Content.ReadAsStringAsync();Assert.DoesNotContain("storedName",body,StringComparison.OrdinalIgnoreCase);
            Assert.Equal("no-store",listed.Headers.CacheControl?.ToString());
            var list=(await listed.Content.ReadFromJsonAsync<ResumeInfo[]>())!;
            Assert.Equal(2,list.Length);Assert.False(Assert.Single(list,x=>x.ResumeId!=info.ResumeId).HasFile);
            var missing=Assert.Single(list,x=>x.ResumeId!=info.ResumeId);
            Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync(route+"/"+missing.ResumeId)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsync(route+"/"+missing.ResumeId+"/default",null)).StatusCode);
            Assert.Empty((await other.GetFromJsonAsync<ResumeInfo[]>(route))!);
            Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.PutAsJsonAsync(url,new{displayName="Not mine"})).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsync(url+"/default",null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.DeleteAsync(url)).StatusCode);
            using var download=await owner.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK,download.StatusCode);
            Assert.Equal("attachment",download.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal(PrivatePdfStore.DocxContentType,download.Content.Headers.ContentType?.MediaType);
            Assert.Equal(bytes,await download.Content.ReadAsByteArrayAsync());
            using var rename=await owner.PutAsJsonAsync(url,new{displayName=" Updated CV "});
            Assert.Equal("Updated CV",(await rename.Content.ReadFromJsonAsync<ResumeInfo>())!.DisplayName);
            Assert.Equal(HttpStatusCode.OK,(await owner.PostAsync(url+"/default",null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync(url)).StatusCode);
            Assert.Single((await owner.GetFromJsonAsync<ResumeInfo[]>(route))!);
            Assert.Single(Directory.GetFiles(path)); // soft-deleted file retained for linked applications
            using var swagger=await guest.GetAsync("/swagger/v1/swagger.json");
            Assert.Equal(HttpStatusCode.OK,swagger.StatusCode);
            Assert.Contains(route,await swagger.Content.ReadAsStringAsync());
        }
        finally{Cleanup(path);}
    }

    [Fact]
    public async Task UploadRateLimitCountsRequestsBeforeFileWorkAndPartitionsByAccount()
    {
        var path=DirectoryName();
        using var host=Host(path,new FakeStore());using var first=host.CreateClient();using var other=host.CreateClient();
        first.DefaultRequestHeaders.Add("X-Test-User","101");other.DefaultRequestHeaders.Add("X-Test-User","102");
        try
        {
            for(var i=0;i<12;i++)
                Assert.Equal(HttpStatusCode.UnsupportedMediaType,(await Upload(first,"invalid"u8.ToArray(),"bad.pdf")).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests,(await Upload(first,"invalid"u8.ToArray(),"bad.pdf")).StatusCode);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType,(await Upload(other,"invalid"u8.ToArray(),"bad.pdf")).StatusCode);
            Assert.False(Directory.Exists(path)); // no file storage for invalid contents
        }
        finally{Cleanup(path);}
    }
}

