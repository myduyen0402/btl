using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Net.Http.Json;

namespace JobPortal.Tests;

public sealed class JobSearchTests
{
    [Fact]
    public async Task UsesVietnamDateAndNormalizesFilters()
    {
        var repo = new RecordingRepository();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero));
        var useCase = new SearchJobs(repo, clock);

        await useCase.ExecuteAsync(new JobSearch("  C#  ", "  ", [2, 4, 2], null, null, null,
            10, SkillMatch.All, JobSort.Deadline, 1, 20), CancellationToken.None);

        Assert.Equal(new DateOnly(2026, 12, 15), repo.Today);
        Assert.Equal("C#", repo.Filter!.Keyword);
        Assert.Null(repo.Filter.Location);
        Assert.Equal(new[] { 2, 4 }, repo.Filter.SkillIds);
        Assert.Equal(SkillMatch.All, repo.Filter.SkillMatch);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(20, 1)]
    [InlineData(21, 2)]
    public void CalculatesTotalPages(int items, int pages) =>
        Assert.Equal(pages, new JobPage(1, 20, items, []).TotalPages);

    [Fact]
    public async Task GuestRequestBindsFiltersAndKeepsCompatiblePagination()
    {
        var repo = new RecordingRepository();
        using var host = Host(repo);
        using var client = host.CreateClient();

        var result = await client.GetFromJsonAsync<JobPage>("/api/jobs?keyword=C%23&skillId=3&skillIds=1&skillIds=3&skillMatch=ALL&categoryId=2&level=Junior&jobType=FullTime&minSalary=5000000&sort=salary&page=2&pageSize=10");

        Assert.NotNull(result);
        Assert.Empty(result.Items);
        Assert.Equal((2, 10, 21, 3), (result.Page, result.PageSize, result.TotalItems, result.TotalPages));
        Assert.Equal(21, result.Total);
        Assert.Equal(new[] { 1, 3 }, repo.Filter!.SkillIds);
        Assert.Equal(JobSort.Salary, repo.Filter.Sort);
        Assert.Equal(SkillMatch.All, repo.Filter.SkillMatch);
        Assert.Equal(2, repo.Filter.CategoryId);
        Assert.Equal("Junior", repo.Filter.Level);
        Assert.Equal("FullTime", repo.Filter.JobType);
        Assert.Equal(5_000_000, repo.Filter.MinSalary);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("sort=title")]
    [InlineData("skillIds=0")]
    [InlineData("skillIds=-2")]
    [InlineData("skillMatch=other")]
    [InlineData("categoryId=0")]
    [InlineData("minSalary=-1")]
    [InlineData("jobType=Other")]
    public async Task RejectsInvalidFilterBeforeCallingRepository(string query)
    {
        var repo = new RecordingRepository();
        using var host = Host(repo);
        using var client = host.CreateClient();
        using var response = await client.GetAsync("/api/jobs?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Null(repo.Filter);
    }

    private static WebApplicationFactory<Program> Host(RecordingRepository repo) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureServices(services =>
            {
                services.RemoveAll<IPublicJobRepository>();
                services.AddSingleton<IPublicJobRepository>(repo);
            });
        });

    private sealed class RecordingRepository : IPublicJobRepository
    {
        public JobSearch? Filter { get; private set; }
        public DateOnly Today { get; private set; }

        public Task<JobPage> SearchAsync(JobSearch filter, DateOnly today, CancellationToken cancellationToken)
        {
            Filter = filter;
            Today = today;
            return Task.FromResult(new JobPage(filter.Page, filter.PageSize, 21, []));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
