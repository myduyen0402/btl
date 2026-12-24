using Serilog;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using JobPortal.Api;
using Microsoft.OpenApi;
using System.Threading.RateLimiting;
using JobPortal.Application;
using JobPortal.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("JobPortal")
    ?? throw new InvalidOperationException("Cần cấu hình ConnectionStrings:JobPortal.");

builder.Host.UseSerilog((_, _, log) => log
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console(new Serilog.Formatting.Json.JsonFormatter()));
builder.Services.AddSingleton(new SqlReadiness(connectionString));
builder.Services.AddHealthChecks().AddCheck<SqlReadyCheck>("sql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Description = "Paste the JWT from POST /api/auth/login."
    });
    options.OperationFilter<BearerOperationFilter>();
});
builder.Services.AddScoped<IAccountStore>(_ => new DapperAccountStore(connectionString));
builder.Services.AddScoped<Accounts>();
builder.Services.AddScoped<IResumeStore>(_ => new DapperResumeStore(connectionString));
builder.Services.AddSingleton<PrivatePdfStore>();
builder.Services.AddScoped<IResumeAccess>(sp => new DapperResumeAccess(connectionString,sp.GetRequiredService<PrivatePdfStore>().OpenVerified));
builder.Services.AddScoped<IRecruitingWorkflow>(_ => new DapperRecruitingWorkflow(connectionString));
CatalogueConfiguration.Register(builder.Services,builder.Configuration,connectionString);
builder.Services.AddScoped<MailHogMail>();
builder.Services.AddScoped<ICompanyCrud>(_ => new DapperCompanyCrud(connectionString));
builder.Services.AddScoped<IRefreshStore>(_ => new DapperRefreshStore(connectionString));
builder.Services.AddScoped<RefreshSessions>();
builder.Services.AddScoped<IPasswordResetStore>(_ => new DapperPasswordResetStore(connectionString));
builder.Services.AddScoped<IDemoMail, MailHogMail>();
JwtAccess.Configure(builder);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("cv-upload", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));

    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddScoped<IPublicJobRepository>(_ => new DapperPublicJobRepository(connectionString));
builder.Services.AddScoped<SearchJobs>();
builder.Services.AddScoped<IPublicJobDetails>(_ => new DapperPublicJobDetails(connectionString));
builder.Services.AddScoped<IApplicantProfiles>(_ => new DapperApplicantProfiles(connectionString));
builder.Services.AddScoped<ICandidateApplications>(sp => new DapperCandidateApplications(connectionString,sp.GetRequiredService<PrivatePdfStore>().Exists));

builder.Services.AddScoped<IApplicationIntake>(_ => new DapperApplicationIntake(connectionString));
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    var input = ctx.Request.Headers["X-Correlation-ID"].ToString();
    var value = Guid.TryParseExact(input, "D", out var supplied) ? supplied.ToString("D") : Guid.NewGuid().ToString("D");
    ctx.TraceIdentifier = value;
    ctx.Response.OnStarting(() => { ctx.Response.Headers["X-Correlation-ID"] = value; return Task.CompletedTask; });
    using (Serilog.Context.LogContext.PushProperty("CorrelationId", value)) await next(ctx);
});
app.UseSerilogRequestLogging(options => options.EnrichDiagnosticContext =
    (diagnostics, ctx) => diagnostics.Set("CorrelationId", ctx.TraceIdentifier));
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = item => item.Tags.Contains("ready") }).AllowAnonymous();
app.MapControllers();
app.Run();

public partial class Program { }






