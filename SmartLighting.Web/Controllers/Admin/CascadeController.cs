using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Application.Cascades;
using SmartLighting.Infrastructure.Cascades;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles = "Administrator")]
public sealed class CascadeController(ICascadeService service, ILogger<CascadeController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? kind, int? id)
    {
        Target? root = kind == null && id == null ? null : new Target(kind ?? "", id ?? 0);
        if (!ModelState.IsValid || root is { Valid: false }) return BadRequest();
        var catalog = await service.ListAsync(root);
        if (root != null && catalog.Roots.Count == 0) return NotFound();
        ViewData["Selected"] = root != null;
        return View(catalog);
    }

    [HttpGet, ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> Preview(string kind, int id, string mode, long? sourceId)
    {
        var target = new Target(kind,id);
        if (!target.Valid || !ModelState.IsValid) return BadRequest();
        if (mode=="Restore")
        {
            var catalog=await service.ListAsync(target);
            if(catalog.Roots.Count==0) return NotFound();
            ViewData["Sources"]=catalog.Operations;
            if(!sourceId.HasValue)
            {
                var source=catalog.Operations.FirstOrDefault();
                if(source==null || source.Owner!=target)
                    return View("Unavailable",catalog);
                sourceId=source.Id;
            }
        }
        var input = new CascadeRequest(target,mode,sourceId);
        if (!ModelState.IsValid || !input.Valid) return BadRequest();
        try {
            var plan=await service.PreviewAsync(input);
            plan.Stamp=Bind(plan.Stamp);
            return View(plan);
        }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    private string Bind(string stamp) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(stamp+"|"+User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value)));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm([FromForm] string kind, [FromForm] int id,
        [FromForm] string mode, [FromForm] long? sourceId, [FromForm] string stamp,
        [FromForm] string reason, [FromForm] bool confirmed)
    {
        var input = new CascadeRequest(new(kind, id), mode, sourceId);
        if (!ModelState.IsValid || !input.Valid || string.IsNullOrWhiteSpace(stamp) ||
            string.IsNullOrWhiteSpace(reason) || reason.Length > 1000 || !confirmed)
            return BadRequest("Перевірте параметри, причину та підтвердження дії.");
        try
        {
            var plan=await service.PreviewAsync(input);
            if(Bind(plan.Stamp)!=stamp) throw new CascadeConflictException();
            long auditId = await service.ConfirmAsync(input, plan.Stamp, reason, confirmed, User);
            TempData["CascadeSuccess"] = $"Операцію №{auditId} виконано. Зміни збережено в журналі аудиту.";
            return input.Root.IsDevice ? RedirectToAction("Edit","EquipmentAdmin",new { id })
                : RedirectToAction("Edit","Territories",new { kind,id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (Exception ex) when (ex is CascadeConflictException || SensorChannels.IsConflict(ex))
        {
            logger.LogWarning("Не завершено каскад {Kind} {Id}. Тип помилки {Type}", kind, id, ex.GetType().Name);
            Response.StatusCode = StatusCodes.Status409Conflict;
            return View("Conflict", input);
        }
    }
}
