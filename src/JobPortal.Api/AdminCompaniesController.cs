using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record SaveCompany(
    [Required, StringLength(150)] string Name,
    [Required, RegularExpression(@"[0-9]{10}(-[0-9]{3})?")] string TaxCode);

[ApiController]
[Authorize(Roles = AccountRoles.Admin)]
[Route("api/admin/companies")]
public sealed class AdminCompaniesController(ICompanyCrud store) : ControllerBase
{
    private int Actor => int.Parse(User.FindFirstValue("sub")!, System.Globalization.CultureInfo.InvariantCulture);

    [HttpGet]
    public async Task<ActionResult<PageResult<Company>>> List(CancellationToken ct,
        [FromQuery, Range(1,int.MaxValue)] int page=1, [FromQuery, Range(1,100)] int pageSize=20,
        [FromQuery, StringLength(100)] string? keyword=null, [FromQuery] string? status=null, [FromQuery] string sort="newest")
    {
        if (status is not (null or "Active" or "Pending" or "Rejected" or "Locked") ||
            sort is not ("newest" or "name" or "name-desc")) return Problem(statusCode:400,title:"Invalid filter or sort.");
        return await store.ListAsync(new(new(page,pageSize),keyword,status,sort),ct);
    }

    [HttpGet("{id:int:min(1)}")]
    public async Task<ActionResult<Company>> Get(int id, CancellationToken ct) =>
        await store.GetAsync(id,ct) is { } company ? Ok(company) : NotFound();

    [HttpPost]
    public async Task<ActionResult<Company>> Create(SaveCompany form, CancellationToken ct)
    {
        try
        {
            var company = (await store.WriteAsync(null,new(form.Name.Trim(),form.TaxCode),Actor,ct))!;
            return CreatedAtAction(nameof(Get), new { id=company.CompanyId }, company);
        }
        catch (DuplicateCompanyException) { return Problem(statusCode:409,title:"Tax code already registered."); }
    }

    [HttpPut("{id:int:min(1)}")]
    public async Task<ActionResult<Company>> Edit(int id, SaveCompany form, CancellationToken ct)
    {
        try
        {
            return await store.WriteAsync(id,new(form.Name.Trim(),form.TaxCode),Actor,ct) is { } company
                ? Ok(company) : NotFound();
        }
        catch (DuplicateCompanyException) { return Problem(statusCode:409,title:"Tax code already registered."); }
    }

    [HttpDelete("{id:int:min(1)}")]
    public async Task<IActionResult> Remove(int id, CancellationToken ct) =>
        await store.RemoveAsync(id,Actor,ct) ? NoContent() : NotFound();
}

