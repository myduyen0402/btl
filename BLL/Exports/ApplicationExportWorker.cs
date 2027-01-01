using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using JobPortal.Model;
using JobPortal.DAL;

namespace JobPortal.BLL;

public sealed class ApplicationExportWorker(IApplicationExports exports,ILogger<ApplicationExportWorker> logger,IConfiguration config):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Opt out only in isolated tests that exercise the queue explicitly; default enabled.
        if(!config.GetValue("ApplicationExports:WorkerEnabled",true))return;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var claimed=await exports.ClaimAsync(stoppingToken);
                if(claimed is not null)await ProcessAsync(claimed,stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
            catch(Exception)
            {
                // Error messages from SQL or workbook parsers may include sensitive values.
                // Only a fixed operational message, never user data or file bytes.
                logger.LogWarning("Application export worker will retry a queue operation.");
            }
            try{await Task.Delay(TimeSpan.FromSeconds(3),stoppingToken);}
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
        }
    }
    public async Task ProcessAsync(ApplicationExportClaim claim,CancellationToken ct)
    {
        try
        {
            // Entire selected job again, not the 5,001-row threshold probe. The worker
            // generates a processing-time view, not a promised request-time snapshot.
            var rows=await exports.ReadRowsAsync(claim.UserId,claim.Role,claim.JobId,claim.ScopeCompanyId,int.MaxValue,ct);
            if(rows is null){await exports.FailAsync(claim,true,ct);return;}
            var bytes=ApplicationExportWorkbook.Write(rows.Rows);
            ct.ThrowIfCancellationRequested();
            _=await exports.CompleteAsync(claim,rows.Rows.Count,bytes,ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception)
        {
            logger.LogWarning("An application export attempt could not be completed.");
            await exports.FailAsync(claim,false,ct);
        }
    }
}
