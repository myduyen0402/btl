using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class ApplicationIntakeService(IApplicationIntake intake)
{
    public Task<IntakeDetail?> DetailAsync(int actor,bool recruiter,int id,CancellationToken ct)
        =>intake.DetailAsync(actor,recruiter,id,ct);
    public Task<IntakeResult> ChangeAsync(int actor,bool recruiter,int id,ApplicationEvent action,IntakeChange edit,CancellationToken ct)
        =>IntakeRules.Validate(recruiter,action,edit) is {} error
            ?Task.FromResult(new IntakeResult(400,Code:"invalid_transition_input",Error:error))
            :intake.ChangeAsync(actor,recruiter,id,action,edit,ct);

    public async Task<IntakeResult?> ChangeRecruiterStatusAsync(int actor,int id,string status,IntakeChange edit,CancellationToken ct)
    {
        ApplicationEvent? action=status switch{"Screening"=>ApplicationEvent.Screen,"Rejected"=>ApplicationEvent.Reject,_=>null};
        // Check scope before returning a conflict; no generic endpoint can invent interviews/offers.
        if(action is null)
            return await intake.DetailAsync(actor,true,id,ct) is null?null:
                new IntakeResult(409,Code:"invalid_transition",Error:"Bước này phải được thực hiện qua nghiệp vụ phỏng vấn hoặc offer.");
        return await ChangeAsync(actor,true,id,action.Value,edit,ct);
    }
}
