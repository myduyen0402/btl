using System.Net;
using System.Net.Http.Json;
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

public sealed class CandidateApplicationTests
{
    private const string Path="/api/candidate/applications";
    [Fact]
    public async Task GuestAndRecruiterCannotSubmitOrList()
    {
        using var host=Host(out var store);using var client=host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync(Path,new{jobId=1,resumeId=1})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(Path)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Role","Recruiter");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync(Path,new{jobId=1,resumeId=1})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Path)).StatusCode);
        Assert.Equal(0,store.Calls);
    }

    [Theory]
    [InlineData(0,1)][InlineData(1,0)][InlineData(-1,1)]
    public async Task RejectInvalidIdsBeforeCallingUseCase(int job,int resume)
    {
        using var host=Host(out var store);using var client=host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Role","Candidate");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(Path,new{jobId=job,resumeId=resume})).StatusCode);
        Assert.Equal(0,store.Calls);
    }

    [Fact]
    public async Task CandidateUsesClaimAndRejectsDuplicate()
    {
        using var host=Host(out var store);using var client=host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Role","Candidate");
        // Ignore attacker-controlled extra identity field; the claim user 17 owns submission.
        using var created=await client.PostAsJsonAsync(Path,new {jobId=21,resumeId=7,coverLetter="Fictional",userId=999});
        Assert.Equal(HttpStatusCode.Created,created.StatusCode);
        var receipt=(await created.Content.ReadFromJsonAsync<ApplicationReceipt>())!;
        Assert.Equal(17,store.Actor);Assert.Equal("Applied",receipt.Status);
        Assert.Contains("no-store",created.Headers.CacheControl!.ToString());
        using var conflict=await client.PostAsJsonAsync(Path,new{jobId=21,resumeId=7});
        Assert.Equal(HttpStatusCode.Conflict,conflict.StatusCode);
        var p=await conflict.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("application_duplicate",p.GetProperty("code").GetString());
        using var mine=await client.GetAsync(Path+"?page=1&pageSize=20&userId=999");
        Assert.Equal(HttpStatusCode.OK,mine.StatusCode);Assert.Equal(17,store.Actor);
        var items=(await mine.Content.ReadFromJsonAsync<PageResult<CandidateApplicationItem>>())!;
        Assert.Single(items.Items);Assert.Equal(1,items.TotalPages);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(Path+"?pageSize=101")).StatusCode);
    }
    private static WebApplicationFactory<Program> Host(out Fake store)
    {
        var instance=new Fake();store=instance;
        return new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");
            b.UseSetting("MailHog:Host","disabled.test");
            b.ConfigureServices(s=>
            {
                s.RemoveAll<ICandidateApplications>();s.AddSingleton<ICandidateApplications>(instance);
                s.AddAuthentication(options=>{options.DefaultAuthenticateScheme="TestApplicant";
                    options.DefaultChallengeScheme="TestApplicant";options.DefaultForbidScheme="TestApplicant";})
                    .AddScheme<AuthenticationSchemeOptions,HeaderAuth>("TestApplicant",_=>{});
            });
        });
    }
    private sealed class HeaderAuth(IOptionsMonitor<AuthenticationSchemeOptions> o,ILoggerFactory l,UrlEncoder e)
        :AuthenticationHandler<AuthenticationSchemeOptions>(o,l,e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if(!Request.Headers.TryGetValue("X-Test-Role",out var role))return Task.FromResult(AuthenticateResult.NoResult());
            var id=new ClaimsIdentity([new Claim("sub","17"),new Claim("role",role.ToString())],
                Scheme.Name,"sub","role");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id),Scheme.Name)));
        }
    }
    private sealed class Fake:ICandidateApplications
    {
        public int Calls,Actor;private ApplicationReceipt? saved;
        public Task<ApplicationSubmission> SubmitAsync(int userId,CandidateApplicationInput input,CancellationToken ct)
        {
            Actor=userId;Calls++;
            if(saved is not null)return Task.FromResult(new ApplicationSubmission(409,Code:"application_duplicate",Error:"Duplicate"));
            saved=new(31,input.JobId,input.ResumeId,"Applied",DateTime.UtcNow);
            return Task.FromResult(new ApplicationSubmission(201,saved));
        }
        public Task<PageResult<CandidateApplicationItem>> ListAsync(int userId,PageRequest page,CancellationToken ct)
        {
            Actor=userId;Calls++;
            CandidateApplicationItem[] items=saved is null?[]:
                [new(saved.ApplicationId,saved.JobId,saved.ResumeId,"Fictional job","Fictional company",saved.Status,saved.AppliedAt)];
            return Task.FromResult(new PageResult<CandidateApplicationItem>(page.Page,page.PageSize,items.Length,items));
        }
    }
}
