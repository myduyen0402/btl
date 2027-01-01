namespace JobPortal.Model;

public enum ResumeAccessKind { Candidate, RecruiterApplication, Admin }

// The returned stream is already authorized and audited. MVC owns it after transfer.
public sealed record ResumeDownload(Stream Content,string ContentType,string DownloadName);
