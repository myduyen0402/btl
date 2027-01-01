namespace JobPortal.Model;

public sealed record PageRequest(int Page, int PageSize)
{
    public long Offset => ((long)Page - 1) * PageSize;
    public bool IsValid => Page > 0 && PageSize is >= 1 and <= 100;
}
public sealed record PageResult<T>(int Page, int PageSize, long TotalItems, IReadOnlyList<T> Items)
{
    public long TotalPages => TotalItems == 0 ? 0 : 1 + (TotalItems - 1) / PageSize;
}
public sealed record Company(int CompanyId, string Name, string TaxCode, string ApprovalStatus, bool IsDeleted);
public sealed record CompanyWrite(string Name, string TaxCode);
public sealed record CompanySearch(PageRequest Page, string? Keyword, string? Status, string Order);

public sealed class DuplicateCompanyException : Exception;
