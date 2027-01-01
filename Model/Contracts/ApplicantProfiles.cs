namespace JobPortal.Model;

public sealed record ProfileSkillEdit(int SkillId, string Level, decimal? YearsExperience);
public sealed class ProfileSkill
{
    public int SkillId { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; }
    public string Level { get; set; } = "";
    public decimal? YearsExperience { get; set; }
}
public sealed class ApplicantProfile
{
    public int ApplicantId { get; set; }
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public DateTime? BirthDate { get; set; }
    public string? Location { get; set; }
    public string? Summary { get; set; }
    public string? DesiredPosition { get; set; }
    public int? DesiredSalary { get; set; }
    public string? Experience { get; set; }
    public string? Education { get; set; }
    public IReadOnlyList<ProfileSkill> Skills { get; set; } = [];
}
public sealed record ApplicantProfileEdit(string FullName,string? Phone,DateOnly? BirthDate,
    string? Location,string? Summary,string? DesiredPosition,int? DesiredSalary,string? Experience,
    string? Education,IReadOnlyList<ProfileSkillEdit> Skills);
