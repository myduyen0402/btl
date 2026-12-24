using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;

namespace JobPortal.Tests;

public sealed class ApplicantProfileTests
{
    private static readonly DateOnly Today=new(2026,12,24);
    private static ApplicantProfileEdit Valid()=>new("  Test Candidate  ","+84912345678",new(2000,1,1),"  Hà Nội  ",
        "summary","Developer",10000000,"experience","education",[new(1,"Good",2.5m)]);
    [Fact]
    public void NormalizesTextAndAcceptsFractionalExperience()
    {
        var result=ProfileRules.Normalize(Valid(),Today);
        Assert.Null(result.Error);Assert.Equal("Test Candidate",result.Value!.FullName);
        Assert.Equal("Hà Nội",result.Value.Location);Assert.Equal(2.5m,Assert.Single(result.Value.Skills).YearsExperience);
    }
    [Theory]
    [InlineData("abc")][InlineData("123")][InlineData("+84 912345678")]
    public void RejectsInvalidPhones(string phone)=>Assert.NotNull(ProfileRules.Normalize(Valid() with{Phone=phone},Today).Error);
    [Fact]
    public void RejectsFutureBirthDateAndNegativeSalaryAndBlankName()
    {
        Assert.NotNull(ProfileRules.Normalize(Valid() with{BirthDate=Today.AddDays(1)},Today).Error);
        Assert.NotNull(ProfileRules.Normalize(Valid() with{DesiredSalary=-1},Today).Error);
        Assert.NotNull(ProfileRules.Normalize(Valid() with{FullName="  "},Today).Error);
    }
    [Fact]
    public void RejectsDuplicateUnknownLevelAndPrecision()
    {
        Assert.NotNull(ProfileRules.Normalize(Valid() with{Skills=[new(1,"Basic",0),new(1,"Expert",2)]},Today).Error);
        Assert.NotNull(ProfileRules.Normalize(Valid() with{Skills=[new(1,"Unknown",0)]},Today).Error);
        Assert.NotNull(ProfileRules.Normalize(Valid() with{Skills=[new(1,"Good",1.23m)]},Today).Error);
        Assert.NotNull(ProfileRules.Normalize(Valid() with{Skills=[new(1,"Good",100m)]},Today).Error);
    }
    [Fact]
    public async Task ProfileAndRecruiterReadRequireAuthentication()
    {
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>b.UseEnvironment("Development"));
        using var client=host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/candidate/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/recruiter/applicants/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PutAsync("/api/candidate/profile",null)).StatusCode);
    }
}
