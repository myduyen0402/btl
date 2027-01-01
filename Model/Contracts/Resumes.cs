namespace JobPortal.Model;

public sealed record ResumeRow(int ResumeId, string DisplayName, string OriginalName, string StoredName,
    string ContentType, long SizeBytes, bool IsDefault = false, DateTime UploadedAt = default);
public sealed record ResumeInfo(int ResumeId, string DisplayName, string OriginalName, long SizeBytes,
    string ContentType = "application/pdf", bool IsDefault = false, DateTime UploadedAt = default, bool HasFile = false);
public sealed record NewResume(string DisplayName, string OriginalName, string StoredName, long SizeBytes,
    string ContentType = "application/pdf");

public enum ResumeWriteStatus { Saved, NoProfile, LimitReached }
public sealed record ResumeWrite(ResumeWriteStatus Status, ResumeRow? Resume = null);
public enum ResumeChangeStatus { Saved, NotFound }
public sealed record ResumeChange(ResumeChangeStatus Status, ResumeRow? Resume = null);
