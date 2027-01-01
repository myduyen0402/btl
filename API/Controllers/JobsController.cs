using System.ComponentModel.DataAnnotations;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

[ApiController]
[Route("api/jobs")]
public sealed class JobsController(SearchJobs searchJobs) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<JobPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<JobPage> List([FromQuery] JobListQuery query, CancellationToken cancellationToken) =>
        await searchJobs.ExecuteAsync(query.ToFilter(), cancellationToken);
}

public sealed class JobListQuery : IValidatableObject
{
    [StringLength(200)] public string? Keyword { get; set; }
    [StringLength(100)] public string? Location { get; set; }
    [Range(1, int.MaxValue)] public int? SkillId { get; set; }
    [MaxLength(20)] public int[] SkillIds { get; set; } = [];
    [RegularExpression("(?i)^(any|all)$")] public string SkillMatch { get; set; } = "any";
    [Range(1, int.MaxValue)] public int? CategoryId { get; set; }
    [RegularExpression("(?i)^(Intern|Fresher|Junior|Middle|Senior|Manager)$")] public string? Level { get; set; }
    [RegularExpression("(?i)^(FullTime|PartTime|Internship|Remote)$")] public string? JobType { get; set; }
    [Range(0, int.MaxValue)] public int? MinSalary { get; set; }
    [RegularExpression("(?i)^(newest|salary|deadline)$")] public string Sort { get; set; } = "newest";
    [Range(1, 100000)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (SkillIds.Any(id => id <= 0))
            yield return new ValidationResult("Mã kỹ năng phải lớn hơn 0.", [nameof(SkillIds)]);
        if (SelectedSkills().Length > 20)
            yield return new ValidationResult("Chọn tối đa 20 kỹ năng.", [nameof(SkillIds)]);
    }

    internal JobSearch ToFilter() => new(Keyword, Location, SelectedSkills(), CategoryId,
        Level, JobType, MinSalary,
        SkillMatch.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? JobPortal.Model.SkillMatch.All : JobPortal.Model.SkillMatch.Any,
        Sort.ToLowerInvariant() switch
        {
            "salary" => JobSort.Salary,
            "deadline" => JobSort.Deadline,
            _ => JobSort.Newest
        }, Page, PageSize);

    private int[] SelectedSkills() => SkillId is int id
        ? [.. SkillIds.Append(id).Distinct()]
        : [.. SkillIds.Distinct()];
}
