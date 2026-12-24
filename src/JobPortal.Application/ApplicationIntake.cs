using JobPortal.Domain;

namespace JobPortal.Application;

public sealed record IntakeHistory(int HistoryId,string? FromStatus,string ToStatus,string? Reason,DateTime ChangedAt);
public sealed record IntakeDetail(int ApplicationId,int JobId,string JobTitle,string CompanyName,
    string Status,byte[] RowVersion,DateTime AppliedAt,IReadOnlyList<IntakeHistory> History);
public sealed record IntakeChange(byte[] RowVersion,string? Reason);
public sealed record IntakeResult(int Status,IntakeDetail? Value=null,string? Code=null,string? Error=null);
public interface IApplicationIntake
{
    Task<IntakeDetail?> DetailAsync(int actor,bool recruiter,int id,CancellationToken ct);
    Task<IntakeResult> ChangeAsync(int actor,bool recruiter,int id,ApplicationEvent action,IntakeChange edit,CancellationToken ct);
}
public static class IntakeRules
{
    public static bool ValidAction(bool recruiter,ApplicationEvent action)=>recruiter
        ?action is ApplicationEvent.Screen or ApplicationEvent.Reject:action==ApplicationEvent.Withdraw;
    public static string? Validate(bool recruiter,ApplicationEvent action,IntakeChange edit)
    {
        if(!ValidAction(recruiter,action))return "Thao tác không được hỗ trợ tại bước này.";
        if(edit.RowVersion is not {Length:8})return "Phiên bản đơn không hợp lệ.";
        if(edit.Reason?.Length>255)return "Lý do tối đa 255 ký tự.";
        if(action==ApplicationEvent.Reject&&string.IsNullOrWhiteSpace(edit.Reason))return "Phải nhập lý do loại hồ sơ.";
        return null;
    }
}
