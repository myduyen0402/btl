using JobPortal.DAL;
using JobPortal.Model;
using System.Net.Mail;

namespace JobPortal.BLL;

public sealed class AccountRegistrationService(Accounts accounts, IDemoMail mail)
{
    public async Task<WorkflowResult<Account>> RegisterAsync(string fullName,string email,string password,
        string? requestedRole,string? companyName,string? taxCode,CancellationToken ct)
    {
        if (!NewPassword.Valid(password))
            return new(400,Error:"Password needs letters and digits and must fit inside 72 UTF-8 bytes.");
        var role=requestedRole?.Trim()??AccountRoles.Candidate;
        Account? account;
        if(role.Equals(AccountRoles.Candidate,StringComparison.OrdinalIgnoreCase)&&companyName is null&&taxCode is null)
            account=await accounts.RegisterAsync(fullName,email,password,ct);
        else if(role.Equals(AccountRoles.Recruiter,StringComparison.OrdinalIgnoreCase)&&
                !string.IsNullOrWhiteSpace(companyName)&&!string.IsNullOrWhiteSpace(taxCode))
            account=await accounts.RegisterRecruiterAsync(fullName,email,password,companyName,taxCode,ct);
        else return new(400,Error:"Choose Candidate or provide company name and tax code for Recruiter.");
        if(account is null)return new(409,Error:"Email or company tax code is already registered.");
        if(mail.Enabled)
        {
            try { await mail.WelcomeAsync(account.Email,ct); }
            catch(SmtpException) { /* Signup already committed. */ }
        }
        return new(201,account);
    }
}
