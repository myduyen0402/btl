namespace JobPortal.Model;

public sealed record RecruiterApplicationFilter(PageRequest Page,string? Status,int? SkillId,string? Name)
{
    public static bool ValidStatus(string? status) => status is null or "Applied" or "Screening" or "Interview" or "Offer" or "Hired" or "Rejected" or "Withdrawn";
    public bool IsValid => Page.IsValid && ValidStatus(Status) && (SkillId is null or >0) && (Name is null || Name.Length<=100);
    // The input is literal text, not a LIKE expression; keep the database's Unicode collation.
    public string? NamePattern
    {
        get
        {
            var text=Name?.Trim();
            return string.IsNullOrEmpty(text)?null:"%"+text.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        }
    }
}
public sealed record RecruiterApplicationRow(int ApplicationId,string FullName,string Status,DateTime AppliedAt)
{
    public IReadOnlyList<string> Skills { get; init; }=[];
}
public sealed record RecruiterApplicationDetail(
    int ApplicationId,int JobId,string JobTitle,string Status,byte[] RowVersion,DateTime AppliedAt,
    string? CoverLetter,string Email,string? ResumeName,string? ResumeContentType,
    ApplicantProfile Profile,IReadOnlyList<IntakeHistory> History);
