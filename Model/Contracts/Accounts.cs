namespace JobPortal.Model;

public static class AccountRoles
{
    public const string Admin = "Admin", Recruiter = "Recruiter", Candidate = "Candidate";
    public const string ApproveJobs = "ApproveJobs", ManageCompanyJobs = "ManageCompanyJobs", SubmitApplications = "SubmitApplications";
}

public sealed record Account(int UserId, string FullName, string Email, string PasswordHash, string Role,
    string Status, int? CompanyId, DateTime? LockedUntil);
public sealed record AccountView(int UserId, string FullName, string Email, string Role, int? CompanyId)
{
    public static AccountView From(Account a) => new(a.UserId, a.FullName, a.Email, a.Role, a.CompanyId);
}
