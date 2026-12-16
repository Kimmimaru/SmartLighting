using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Cascades;
using SmartLighting.Infrastructure.Cascades;

namespace SmartLighting.Web.Controllers;

[Authorize(Roles="Administrator"),ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class RemovalController(RemovalService service):Controller
{
    [HttpGet]
    public async Task<IActionResult> Preview(string kind,string id)
    {
        if(!ModelState.IsValid || !RemovalService.Valid(kind,id)) return BadRequest();
        try { return View(await service.Preview(kind,id,User)); }
        catch(KeyNotFoundException){return NotFound();}
        catch(UnauthorizedAccessException){return Forbid();}
        catch(SqlException){return StatusCode(409,"Не вдалося перевірити залежності. Оновіть перегляд.");}
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm([FromForm]string kind,[FromForm]string id,[FromForm]string stamp,
        [FromForm]string reason,[FromForm]bool confirmed)
    {
        if(!ModelState.IsValid || !RemovalService.Valid(kind,id) || !confirmed ||
           string.IsNullOrWhiteSpace(reason) || reason.Length>1000 || string.IsNullOrWhiteSpace(stamp))
            return BadRequest("Вкажіть причину й підтвердьте незворотність.");
        try
        {
            int n=await service.Confirm(kind,id,stamp,reason,confirmed,User);
            TempData["Success"]=$"Видалено назавжди. Кількість об’єктів — {n}. Аудит збережено.";
            return kind switch {
                "Employee"=>RedirectToAction("Index","Employees"),
                "Controller" or "Sensor"=>RedirectToAction("Devices","Equipment",null,kind=="Sensor"?"sensors":"controllers"),
                "Luminaire"=>RedirectToAction("Index","Equipment"),
                _=>RedirectToAction("Index","Territories",new {kind})
            };
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(KeyNotFoundException){return NotFound();}
        catch(Exception e) when(e is CascadeConflictException or SqlException or DbUpdateException)
        {
            ModelState.Clear();
            Response.StatusCode=409;
            ViewData["Changed"]=true;
            try { return View("Preview",await service.Preview(kind,id,User)); }
            catch(KeyNotFoundException){return NotFound();}
            catch(UnauthorizedAccessException){return Forbid();}
            catch(SqlException){return Conflict("Зміни скасовано. Перевірте доступність стенда.");}
        }
    }
}
