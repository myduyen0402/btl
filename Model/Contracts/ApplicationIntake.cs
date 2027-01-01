namespace JobPortal.Model;

public sealed record IntakeHistory(int HistoryId,string? FromStatus,string ToStatus,string? Reason,DateTime ChangedAt);
public sealed record IntakeDetail(int ApplicationId,int JobId,string JobTitle,string CompanyName,
    string Status,byte[] RowVersion,DateTime AppliedAt,IReadOnlyList<IntakeHistory> History);
public sealed record IntakeChange(byte[] RowVersion,string? Reason);
public sealed record IntakeResult(int Status,IntakeDetail? Value=null,string? Code=null,string? Error=null);
