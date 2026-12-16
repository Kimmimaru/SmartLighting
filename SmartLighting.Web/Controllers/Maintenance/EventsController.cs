using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.History;
using SmartLighting.Infrastructure.Lighting;
using SmartLighting.Infrastructure.Repairs;
using SmartLighting.Web.Models;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles="Administrator,Dispatcher,Technician")]
[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
public sealed class EventsController(SmartLightingDbContext db, LiveService live, RepairService repairs) :
    Microsoft.AspNetCore.Mvc.Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string filter="open", int page=1)
    {
        page=Math.Clamp(page,1,100000);
        var q=db.Incidents.AsNoTracking().Include(i=>i.Device).AsQueryable();
        q=filter switch {
            "closed"=> q.Where(i=>i.ResolvedAt!=null),
            "new"=> q.Where(i=>i.ResolvedAt==null && i.AcknowledgedAt==null),
            _=>q.Where(i=>i.ResolvedAt==null)
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            search=search.Trim();
            long.TryParse(search.TrimStart('№','#'),out var number);
            q=q.Where(i=>i.IncidentId==number || i.Device.DeviceCode.Contains(search) || i.Device.Name.Contains(search));
        }
        var items=await q.OrderByDescending(i=>i.OpenedAt).ThenByDescending(i=>i.IncidentId)
            .Skip((page-1)*20).Take(21).ToListAsync();
        return View(new EventList(items,search,filter,page,await db.HasTasks()));
    }

    [HttpGet]
    public async Task<IActionResult> Details(long id)
    {
        var incident=await db.Incidents.AsNoTracking().Include(x=>x.Device).Include(x=>x.ResolutionMessage)
            .Include(x=>x.MaintenanceRecords).SingleOrDefaultAsync(x=>x.IncidentId==id);
        if (incident==null) return NotFound();
        var ready=await db.HasTasks();
        var jobs=ready ? await db.IncidentAssignments.AsNoTracking().Where(x=>x.IncidentId==id)
            .OrderBy(x=>x.AssignmentId).ToListAsync() : new List<IncidentAssignment>();
        var staff=await db.Staff().OrderBy(x=>x.FullName).ToDictionaryAsync(x=>x.Id);
        var point = new EquipmentPoint(incident.DeviceId,incident.OpenedAt);
        var locations = await db.Locations(incident.MaintenanceRecords.Select(r =>
            new EquipmentPoint(r.DeviceId,r.PerformedAt)).Append(point));
        var people = jobs.SelectMany(j => new Guid?[] { j.DispatcherUserId,j.TechnicianUserId,j.CancelledByUserId })
            .Concat(incident.MaintenanceRecords.Select(r => (Guid?)r.TechnicianUserId))
            .Append(incident.AcknowledgedByUserId).OfType<Guid>().Select(NameKey.Person);
        return View(new EventCard(incident,jobs,staff,locations[point],ready,await live.IsTest(),
            await HistoryNames.Load(db,people),locations));
    }

    [HttpPost,Authorize(Roles="Dispatcher"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Change([FromRoute] long id,[FromForm] DispatchForm input)
    {
        if (!ModelState.IsValid || input.Kind is not ("assign" or "cancel" or "ack"))
            return BadRequest("Перевірте поля форми призначення.");
        try
        {
            await repairs.Dispatch(User,id,new(input.Kind,input.Version,input.Technician,input.Comment,input.Reason));
            TempData["Success"]=input.Kind switch {
                "ack"=>"Сповіщення підтверджено.", "cancel"=>"Призначення скасовано.",
                _=>"Техніка призначено. Завдання доступне в розділі «Мої завдання» виконавця."
            };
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
