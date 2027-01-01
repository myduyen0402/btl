namespace JobPortal.Model;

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
