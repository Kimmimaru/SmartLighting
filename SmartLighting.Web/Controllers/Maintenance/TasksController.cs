using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Lighting;
using SmartLighting.Infrastructure.Repairs;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles="Technician")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class TasksController(SmartLightingDbContext db, LiveService live, RepairService repairs) :
    Microsoft.AspNetCore.Mvc.Controller
{
    private Guid Who => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private IQueryable<IncidentAssignment> Mine => db.IncidentAssignments.AsNoTracking().Include(x=>x.Incident)
        .ThenInclude(i=>i.Device).Where(x=>x.TechnicianUserId==Who);

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string filter="active", int page=1)
    {
        page=Math.Clamp(page,1,100000);
        if (!await db.HasTasks()) return View(new TaskList([],search,filter,page,false));
        var q=filter switch {
            "waiting"=>Mine.Where(x=>x.ReportedAt!=null && x.Incident.ResolvedAt==null && x.FailedAgainAt==null),
            "done"=>Mine.Where(x=>x.CancelledAt!=null || x.Incident.ResolvedAt!=null || x.FailedAgainAt!=null),
            _=>Mine.Where(x=>x.CancelledAt==null && x.ReportedAt==null && x.Incident.ResolvedAt==null)
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            search=search.Trim();
            long.TryParse(search.TrimStart('№','#'),out var number);
            q=q.Where(x=>x.IncidentId==number || x.AssignmentId==number || x.Incident.Device.DeviceCode.Contains(search));
        }
        var items=await q.OrderByDescending(x=>x.AssignmentId).Skip((page-1)*20).Take(21).ToListAsync();
        return View(new TaskList(items,search,filter,page,true));
    }

    [HttpGet]
    public async Task<IActionResult> Details(long id)
    {
        if (!await db.HasTasks()) return View("Unavailable");
        var job=await Mine.Include(x=>x.Work).SingleOrDefaultAsync(x=>x.AssignmentId==id);
        if (job==null) return NotFound();
        var dispatcher=await db.Staff().Where(x=>x.Id==job.DispatcherUserId).Select(x=>x.FullName).SingleAsync();
        var point = new EquipmentPoint(job.Incident.DeviceId,job.Incident.OpenedAt);
        var work = job.Work == null ? null : new EquipmentPoint(job.Work.DeviceId,job.Work.PerformedAt);
        var locations = await db.Locations(work == null ? [point] : [point,work]);
        var names = await HistoryNames.Load(db,[NameKey.Person(job.DispatcherUserId),NameKey.Person(job.TechnicianUserId)]);
        return View(new TaskCard(job,locations[point],names.Employee(job.DispatcherUserId,job.AssignedAt),
            dispatcher,names.Employee(job.TechnicianUserId,job.AssignedAt),await live.IsTest(),
            work == null ? null : locations[work],work == null ? null : names.Employee(job.TechnicianUserId,work.At)));
    }

    [HttpGet]
    public async Task<IActionResult> Finish(long id)
    {
        if (!await db.HasTasks()) return View("Unavailable");
        var job=await Mine.SingleOrDefaultAsync(x=>x.AssignmentId==id);
        if (job==null) return NotFound();
        if (job.CancelledAt!=null || job.ReportedAt!=null) return RedirectToAction(nameof(Details),new { id });
        ViewData["Job"]=job;
        return View(new FinishForm { Performed=KyivTime.Local(LiveService.Now) });
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Finish([FromRoute] long id,[FromForm] FinishForm form)
    {
        if (!await db.HasTasks()) return View("Unavailable");
        var job=await Mine.SingleOrDefaultAsync(x=>x.AssignmentId==id);
        if (job==null) return NotFound();
        if (!KyivTime.TryUtc(form.Performed.GetValueOrDefault(),out var performed))
            ModelState.AddModelError(nameof(form.Performed),KyivTime.Invalid);
        else if (performed < job.AssignedAt || performed > LiveService.Now)
            ModelState.AddModelError(nameof(form.Performed),"Вкажіть час від призначення до поточного моменту.");
        if (!ModelState.IsValid) { ViewData["Job"]=job; return View(form); }
        try
        {
            await repairs.Finish(User,id,new(form.WorkType,form.Description,form.Result,performed));
            TempData["Success"]="Роботу зареєстровано. Стан пристрою визначає сервер за сигналами контролера.";
            return RedirectToAction(nameof(Details),new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (RepairConflict ex)
        {
            Response.StatusCode=409;
            ViewData["Fresh"]=Url.Action(nameof(Details),new { id });
            return View("RepairConflict",ex.Message);
        }
    }
}
