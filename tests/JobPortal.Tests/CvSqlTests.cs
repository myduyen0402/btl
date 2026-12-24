using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Xunit;

namespace JobPortal.Tests;

public sealed class CvSqlTests
{
    [IsolatedSqlFact]
    public async Task PdfIsPrivateAndOnlyItsOwnerDownloadsIt()
    {
        var cs=Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var cfg=new SqlConnectionStringBuilder(cs);
        Assert.StartsWith("JobPortalDb_DotTest_",cfg.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("localhost",cfg.DataSource,StringComparison.OrdinalIgnoreCase);
        var key=Guid.NewGuid().ToString("N");
        var first=$"cv.{key}.owner@example.test";
        var second=$"cv.{key}.other@example.test";
        var dir=Path.Combine(Path.GetTempPath(),"jobportal-test-cv-"+key);
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:JobPortal",cs);
            b.UseSetting("ResumeStorage:Path",dir);
        });
        using var client=host.CreateClient();
        const string route="/api/candidate/resumes";
        const string pass="Test-only-pdf-03!";
        using var db=new SqlConnection(cs);
        await db.OpenAsync();
        async Task<string> Signup(string email)
        {
            using var r=await client.PostAsJsonAsync("/api/auth/register",new {fullName="Fictional test",email,password=pass});
            Assert.Equal(HttpStatusCode.Created,r.StatusCode);
            using var l=await client.PostAsJsonAsync("/api/auth/login",new {email,password=pass});
            Assert.Equal(HttpStatusCode.OK,l.StatusCode);
            return (await l.Content.ReadFromJsonAsync<AccessToken>())!.Token;
        }
        async Task<HttpResponseMessage> Upload(byte[] data,string name)
        {
            using var form=new MultipartFormDataContent();
            var file=new ByteArrayContent(data);
            file.Headers.ContentType=new MediaTypeHeaderValue("application/pdf");
            form.Add(file,"file",name);
            return await client.PostAsync(route,form);
        }
        try
        {
            var doc=MakePdf();
            using var guest=await Upload(doc,"Fictional.pdf");
            Assert.Equal(HttpStatusCode.Unauthorized,guest.StatusCode);
            var owner=await Signup(first);
            var other=await Signup(second);
            client.DefaultRequestHeaders.Authorization=new("Bearer",owner);
            using var wrong=await Upload("not a PDF"u8.ToArray(),"bad.pdf");
            Assert.Equal(HttpStatusCode.UnsupportedMediaType,wrong.StatusCode);
            using var truncated=await Upload("%PDF-1.4 missing tail"u8.ToArray(),"truncated.pdf");
            Assert.Equal(HttpStatusCode.UnsupportedMediaType,truncated.StatusCode);
            using var large=await Upload(new byte[PrivatePdfStore.Limit+1],"large.pdf");
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge,large.StatusCode);
            using var added=await Upload(doc,"../Fictional CV.pdf");
            Assert.Equal(HttpStatusCode.Created,added.StatusCode);
            var info=(await added.Content.ReadFromJsonAsync<ResumeInfo>())!;
            Assert.Equal("Fictional CV.pdf",info.OriginalName);
            var filePath=Assert.Single(Directory.GetFiles(dir));
            Assert.Matches("^[a-f0-9]{32}[.]pdf$",Path.GetFileName(filePath));
            using var get=await client.GetAsync($"{route}/{info.ResumeId}");
            Assert.Equal(HttpStatusCode.OK,get.StatusCode);
            Assert.Equal("attachment",get.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal(doc,await get.Content.ReadAsByteArrayAsync());
            client.DefaultRequestHeaders.Authorization=new("Bearer",other);
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"{route}/{info.ResumeId}")).StatusCode);
            client.DefaultRequestHeaders.Authorization=new("Bearer",owner);
            File.Delete(filePath);
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"{route}/{info.ResumeId}")).StatusCode);
        }
        finally
        {
            await using var q=db.CreateCommand();
            q.CommandText="""
                DECLARE @IDs TABLE(id int PRIMARY KEY);
                INSERT @IDs SELECT UserId FROM dbo.Users WHERE Email IN(@First,@Second);
                DELETE r FROM dbo.Resumes r JOIN dbo.Applicants a ON r.ApplicantId=a.ApplicantId JOIN @IDs x ON x.id=a.UserId;
                DELETE dbo.Applicants WHERE UserId IN(SELECT id FROM @IDs);
                DELETE dbo.RefreshTokens WHERE UserId IN(SELECT id FROM @IDs);
                DELETE dbo.AuditLogs WHERE UserId IN(SELECT id FROM @IDs);
                DELETE dbo.Users WHERE UserId IN(SELECT id FROM @IDs);
                """;
            q.Parameters.AddWithValue("@First",first);
            q.Parameters.AddWithValue("@Second",second);
            await q.ExecuteNonQueryAsync();
            if(Directory.Exists(dir))
            {
                foreach(var f in Directory.GetFiles(dir,"*.pdf")) File.Delete(f);
                Directory.Delete(dir);
            }
        }
    }

    private static byte[] MakePdf()
    {
        var pdf=new StringBuilder("%PDF-1.4\n");
        string[] objects=[
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 120] >>"
        ];
        var offsets=new List<int>();
        for(int i=0;i<objects.Length;i++){offsets.Add(pdf.Length);pdf.Append($"{i+1} 0 obj\n{objects[i]}\nendobj\n");}
        var xref=pdf.Length;
        pdf.Append("xref\n0 4\n0000000000 65535 f \n");
        foreach(var offset in offsets)pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}

public sealed class PasswordUnitTests
{
    [Fact]
    public void BCryptAndVerifiedLegacyStayCompatible()
    {
        const string secret="Candidate-only-31!";
        var current=new AccountPasswords();
        var hash=current.Hash(secret);
        Assert.StartsWith("b1:",hash);
        Assert.True(current.Verify(hash,secret,out var rehash));
        Assert.False(rehash);
        Assert.False(current.Verify(hash,"not-the-password",out _));
        var before=new PasswordHasher<object>().HashPassword(new object(),secret);
        Assert.True(current.Verify(before,secret,out rehash));
        Assert.True(rehash);
        Assert.False(current.Verify(hash[3..],secret,out _)); // fixture-style unmarked hash is not accepted
    }
}

