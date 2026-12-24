using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record CatalogueInput([Required, StringLength(100)] string Name);

[ApiController]
public sealed class CatalogueController(ICatalogueStore store, CatalogueCache cache) : ControllerBase
{
    private int Actor => int.Parse(User.FindFirstValue("sub")!, CultureInfo.InvariantCulture);
    private static bool ValidKind(string kind) => kind is "skills" or "categories";

    [AllowAnonymous, HttpGet("api/jobs/catalogue")]
    public async Task<IActionResult> Public(CancellationToken ct) => Ok(await cache.ReadAsync(store.ActiveAsync, ct));

    [Authorize(Roles=AccountRoles.Admin), HttpGet("api/admin/catalogue/{kind}")]
    public async Task<IActionResult> List(string kind, CancellationToken ct)
        => ValidKind(kind) ? Ok(await store.ListAsync(kind, ct)) : NotFound();

    [Authorize(Roles=AccountRoles.Admin), HttpPost("api/admin/catalogue/{kind}")]
    public Task<IActionResult> Create(string kind, CatalogueInput input, CancellationToken ct)
        => Change(kind, null, input.Name, false, ct);

    [Authorize(Roles=AccountRoles.Admin), HttpPut("api/admin/catalogue/{kind}/{id:int:min(1)}")]
    public Task<IActionResult> Edit(string kind, int id, CatalogueInput input, CancellationToken ct)
        => Change(kind, id, input.Name, false, ct);

    [Authorize(Roles=AccountRoles.Admin), HttpPost("api/admin/catalogue/{kind}/{id:int:min(1)}/retire")]
    public Task<IActionResult> Retire(string kind, int id, CancellationToken ct)
        => Change(kind, id, null, true, ct);

    private async Task<IActionResult> Change(string kind, int? id, string? name, bool retire, CancellationToken ct)
    {
        if (!ValidKind(kind)) return NotFound();
        var result = await cache.MutateAsync(() => store.ChangeAsync(kind, Actor, id, name, retire, ct),
            r => r.Status is 200 or 201, ct);
        return Apply(result);
    }

    [Authorize(Roles=AccountRoles.Admin), HttpGet("api/admin/catalogue/skills/template")]
    public IActionResult Template() => File(SkillWorkbook.Template(), SkillWorkbook.ContentType, "skills-template.xlsx");

    [Authorize(Roles=AccountRoles.Admin), HttpPost("api/admin/catalogue/skills/import")]
    [RequestSizeLimit(SkillWorkbook.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit=SkillWorkbook.MaxBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Import(IFormFile file, CancellationToken ct, [FromQuery] bool preview = true)
    {
        if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ||
            file.Length is < 1 or > SkillWorkbook.MaxBytes)
            return Problem(statusCode:400, title:"Cần file .xlsx nhỏ hơn hoặc bằng 5 MB.");
        IReadOnlyList<SkillImportInput> rows;
        try
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct); buffer.Position = 0;
            rows = SkillWorkbook.Read(buffer);
        }
        catch (InvalidDataException ex) { return Problem(statusCode:400,title:ex.Message); }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or StackOverflowException or AccessViolationException))
        { return Problem(statusCode:400,title:"Không đọc được file Excel hợp lệ."); }
        var result = preview
            ? await store.ImportSkillsAsync(Actor, rows, true, ct)
            : await cache.MutateAsync(() => store.ImportSkillsAsync(Actor, rows, false, ct),
                r => r.Status == 200 && r.Value?.Rows.Any(x => x.Status == "created") == true, ct);
        return Apply(result);
    }

    private IActionResult Apply<T>(WorkflowResult<T> result)
        => result.Status >= 400 ? Problem(statusCode:result.Status, title:result.Error) : StatusCode(result.Status, result.Value);
}

