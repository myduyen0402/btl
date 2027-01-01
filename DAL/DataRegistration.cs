using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JobPortal.DAL;

// Composition of storage adapters only. No API controllers or BLL references here.
public static class DataRegistration
{
    public static IServiceCollection AddJobPortalData(this IServiceCollection services, IConfiguration config,
        string connectionString, string contentRoot, string? webRoot, bool development)
    {
        services.AddSingleton(new SqlReadiness(connectionString));
        services.AddScoped<IAccountStore>(_ => new DapperAccountStore(connectionString));
        services.AddScoped<IResumeStore>(_ => new DapperResumeStore(connectionString));
        services.AddSingleton(_ => new PrivatePdfStore(config["ResumeStorage:Path"],contentRoot,webRoot));
        services.AddScoped<IResumeAccess>(sp => new DapperResumeAccess(connectionString,sp.GetRequiredService<PrivatePdfStore>().OpenVerified));
        services.AddScoped<IRecruitingWorkflow>(_ => new DapperRecruitingWorkflow(connectionString));
        CatalogueConfiguration.Register(services,config,connectionString);
        services.AddScoped(_=>new MailHogMail(config,development));
        services.AddScoped<IDemoMail>(sp=>sp.GetRequiredService<MailHogMail>());
        services.AddScoped<ICompanyCrud>(_ => new DapperCompanyCrud(connectionString));
        services.AddScoped<IRefreshStore>(_ => new DapperRefreshStore(connectionString));
        services.AddScoped<IPasswordResetStore>(_ => new DapperPasswordResetStore(connectionString));
        services.AddScoped<IPublicJobRepository>(_ => new DapperPublicJobRepository(connectionString));
        services.AddScoped<IPublicJobDetails>(_ => new DapperPublicJobDetails(connectionString));
        services.AddScoped<IApplicantProfiles>(_ => new DapperApplicantProfiles(connectionString));
        services.AddScoped<ICandidateApplications>(sp => new DapperCandidateApplications(connectionString,sp.GetRequiredService<PrivatePdfStore>().Exists));
        services.AddScoped<IApplicationIntake>(_ => new DapperApplicationIntake(connectionString));
        services.AddSingleton<IApplicationExports>(_ => new DapperApplicationExports(connectionString));
        services.AddScoped<IRecruiterApplications>(_ => new DapperRecruiterApplications(connectionString));
        return services;
    }
}
