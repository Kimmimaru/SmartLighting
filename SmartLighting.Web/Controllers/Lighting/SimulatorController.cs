using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Application.Lighting;
using SmartLighting.Infrastructure.Lighting;

namespace SmartLighting.Web.Controllers;

// На цьому маршруті Identity cookie не надає жодних прав.
// Сервіс звіряє ідентифікатор і ключ на кожному запиті, включно з конфігурацією.
[ApiController, AllowAnonymous, Route("api/simulator/{id:int}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SimulatorController(LiveService live) : ControllerBase
{
    [HttpGet("configuration")]
    public Task<IActionResult> Configuration(int id) => WithKey(k => live.Configuration(id,k));

    [HttpPost("frame"), RequestSizeLimit(131072)]
    public Task<IActionResult> Update(int id,[FromBody] Frame frame) => WithKey(k => live.Process(id,k,frame));

    private async Task<IActionResult> WithKey<T>(Func<string,Task<T>> handle)
    {
        if (!Request.IsHttps || !Request.Headers.TryGetValue("X-Controller-Key",out var key) ||
            key.Count != 1 || key.ToString().Length != 64) return Unauthorized();
        try { return Ok(await handle(key.ToString())); }
        catch (UnauthorizedAccessException) { return Unauthorized(); }
        catch (DeskError e) { return Conflict(new { error = e.Message }); }
        catch (DbUpdateException) { return Conflict(new { error = "Конфлікт запису. Оновіть стан." }); }
    }
}

public sealed class MonitorWorker(IServiceScopeFactory scopes, ILogger<MonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<LiveService>().Sweep();
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            { logger.LogWarning("Перевірку станів буде повторено ({Kind}).",ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(token));
    }
}
