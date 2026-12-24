using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using JobPortal.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JobPortal.Tests;

public sealed class ResumeAccessHttpTests
{
    private sealed class FakeAccess:IResumeAccess
    {
        public List<(int Actor,ResumeAccessKind Kind,int Id)> Calls {get;}=[];
        public Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct)
        {
            Calls.Add((actor,kind,id));
            var allowed=(actor,kind,id) is (42,ResumeAccessKind.Candidate,7)
                or (99,ResumeAccessKind.RecruiterApplication,15) or (1,ResumeAccessKind.Admin,7);
            return Task.FromResult(allowed?new ResumeDownload(new MemoryStream("%PDF-1.4 synthetic"u8.ToArray()),
                "application/pdf","CV-mau.pdf"):null);
        }
    }
    private sealed class FixtureAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if(!Request.Headers.TryGetValue("X-Test-User",out var user))return Task.FromResult(AuthenticateResult.NoResult());
            var role=Request.Headers["X-Test-Role"].ToString();
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",user.ToString()),new Claim(ClaimTypes.Role,role)],Scheme.Name)),Scheme.Name)));
        }
    }
    [Fact]
    public async Task RolesRouteTheCorrectObjectIdAndReturnPrivateAttachment()
    {
        var access=new FakeAccess();
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s=>
            {
                s.RemoveAll<IResumeAccess>();s.AddSingleton<IResumeAccess>(access);
                s.AddAuthentication("Fixture").AddScheme<AuthenticationSchemeOptions,FixtureAuth>("Fixture",_=>{});
            });
        });
        using var guest=host.CreateClient();
        using var candidate=Client(42,"Candidate");using var recruiter=Client(99,"Recruiter");
        using var foreign=Client(100,"Recruiter");using var admin=Client(1,"Admin");
        HttpClient Client(int id,string role)
        {
            var c=host.CreateClient();c.DefaultRequestHeaders.Add("X-Test-User",id.ToString());c.DefaultRequestHeaders.Add("X-Test-Role",role);return c;
        }
        const string owner="/api/candidate/resumes/7";
        const string linked="/api/recruiter/applications/15/resume";
        const string all="/api/admin/resumes/7/download";
        async Task Expect(HttpClient c,string url,HttpStatusCode code)
        {
            using var r=await c.GetAsync(url);Assert.Equal(code,r.StatusCode);
            if(code==HttpStatusCode.OK)
            {
                Assert.Equal("attachment",r.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Equal("application/pdf",r.Content.Headers.ContentType?.MediaType);
                Assert.Equal("%PDF-1.4 synthetic"u8.ToArray(),await r.Content.ReadAsByteArrayAsync());
                Assert.True(r.Headers.CacheControl?.NoStore);
                Assert.Equal("nosniff",Assert.Single(r.Headers.GetValues("X-Content-Type-Options")));
            }
        }
        await Expect(guest,linked,HttpStatusCode.Unauthorized);
        await Expect(candidate,linked,HttpStatusCode.Forbidden);
        await Expect(recruiter,owner,HttpStatusCode.Forbidden);
        await Expect(recruiter,all,HttpStatusCode.Forbidden);
        await Expect(candidate,all,HttpStatusCode.Forbidden);
        await Expect(admin,linked,HttpStatusCode.Forbidden);
        Assert.Empty(access.Calls);
        await Expect(candidate,owner,HttpStatusCode.OK);
        // The unrecognized query parameter cannot override the application-linked ID.
        await Expect(recruiter,linked+"?resumeId=900",HttpStatusCode.OK);
        await Expect(foreign,linked,HttpStatusCode.NotFound);
        await Expect(admin,all,HttpStatusCode.OK);
        Assert.Equal(new[]{(42,ResumeAccessKind.Candidate,7),(99,ResumeAccessKind.RecruiterApplication,15),
            (100,ResumeAccessKind.RecruiterApplication,15),(1,ResumeAccessKind.Admin,7)},access.Calls);
    }
}

