using JobPortal.DAL;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JobPortal.BLL;

public static class BusinessRegistration
{
    public static IServiceCollection AddJobPortalBusiness(this IServiceCollection services,IConfiguration config,
        string connectionString,string contentRoot,string? webRoot,bool development)
    {
        services.AddJobPortalData(config,connectionString,contentRoot,webRoot,development);
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<Accounts>();
        services.AddScoped<RefreshSessions>();
        services.AddScoped<AccountRegistrationService>();
        services.AddScoped<PasswordResetService>();
        services.AddScoped<SearchJobs>();
        services.AddScoped<PublicJobDetailsService>();
        services.AddScoped<CompanyCrudService>();
        services.AddScoped<RecruitingWorkflowService>();
        services.AddScoped<CatalogueService>();
        services.AddScoped<ApplicantProfilesService>();
        services.AddScoped<ResumeService>();
        services.AddScoped<CandidateApplicationsService>();
        services.AddScoped<ApplicationIntakeService>();
        services.AddScoped<RecruiterApplicationsService>();
        services.AddScoped<ApplicationExportService>();
        services.AddSingleton<ReadinessService>();
        services.AddHostedService<ApplicationExportWorker>();
        return services;
    }
}
