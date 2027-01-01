namespace JobPortal.Model;

public static class ProfileRules
{
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value)?null:value.Trim();
    public static (ApplicantProfileEdit? Value, string? Error) Normalize(ApplicantProfileEdit input,DateOnly today)
    {
        var name=Clean(input.FullName);var phone=Clean(input.Phone);
        if(name is null||name.Length>100||name.Any(char.IsControl))return(null,"Họ tên cần từ 1 đến 100 ký tự hợp lệ.");
        if(phone is not null&&!System.Text.RegularExpressions.Regex.IsMatch(phone,@"^\+?[0-9]{9,15}$"))
            return(null,"Số điện thoại phải gồm 9–15 chữ số, có thể bắt đầu bằng +.");
        if(input.BirthDate>today)return(null,"Ngày sinh không được ở tương lai.");
        if(input.DesiredSalary<0)return(null,"Lương mong muốn không được âm.");
        if(input.Location?.Length>100||input.DesiredPosition?.Length>100||
           input.Summary?.Length>10000||input.Experience?.Length>10000||input.Education?.Length>10000)
            return(null,"Nội dung vượt quá độ dài cho phép.");
        if(input.Skills is null||input.Skills.Count>50||input.Skills.Any(x=>x is null||x.SkillId<=0||
           x.Level is not ("Basic" or "Good" or "Expert")||
           x.YearsExperience is <0 or >99.9m ||
           (x.YearsExperience.HasValue&&decimal.Round(x.YearsExperience.Value,1)!=x.YearsExperience.Value)))
            return(null,"Kỹ năng không hợp lệ (tối đa 50; số năm từ 0 đến 99,9, tối đa một chữ số thập phân).");
        if(input.Skills.Select(x=>x.SkillId).Distinct().Count()!=input.Skills.Count)
            return(null,"Không được chọn trùng kỹ năng.");
        return(input with {FullName=name,Phone=phone,Location=Clean(input.Location),Summary=Clean(input.Summary),
            DesiredPosition=Clean(input.DesiredPosition),Experience=Clean(input.Experience),Education=Clean(input.Education)},null);
    }
}
