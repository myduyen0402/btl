using JobPortal.Model;

namespace JobPortal.DAL;

public interface IApplicationIntake
{
    Task<IntakeDetail?> DetailAsync(int actor,bool recruiter,int id,CancellationToken ct);
    Task<IntakeResult> ChangeAsync(int actor,bool recruiter,int id,ApplicationEvent action,IntakeChange edit,CancellationToken ct);
}
