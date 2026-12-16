using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SmartLighting.Web;

public sealed class PageErrors : IResultFilter
{
    public static bool Machine(HttpRequest r) =>
        r.Path.StartsWithSegments("/api") || r.Path.StartsWithSegments("/Operations/Snapshot") ||
        r.Path.StartsWithSegments("/Operations/Manual") || r.Path.StartsWithSegments("/Operations/Acknowledge") ||
        r.Path.StartsWithSegments("/Operations/Result") || r.Query["csv"] == "true" ||
        r.Headers["X-Requested-With"] == "XMLHttpRequest" ||
        r.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    public void OnResultExecuting(ResultExecutingContext context)
    {
        // Only replace plain MVC messages. Preserve populated Razor validation and conflict views.
        if (!Machine(context.HttpContext.Request) && context.Controller is Controller c &&
            context.Result is ObjectResult { Value: string message, StatusCode: 400 or 403 or 404 or 409 } error)
        {
            context.HttpContext.Response.StatusCode = error.StatusCode.Value;
            context.Result = c.View("ProblemPage", message);
        }
    }
    public void OnResultExecuted(ResultExecutedContext context) { }

    public static async Task Render(HttpContext context)
    {
        if (Machine(context.Request))
        {
            if (context.Response.StatusCode >= 500)
                await context.Response.WriteAsJsonAsync(new { error = "Не вдалося обробити запит." });
            return;
        }
        var status = context.Response.StatusCode;
        var (title, help) = status switch
        {
            400 => ("Некоректний запит", "Відкрийте форму повторно й перевірте введені дані."),
            401 => ("Сеанс завершено", "Увійдіть у систему повторно."),
            403 => ("Доступ заборонено", "Оберіть доступний розділ або зверніться до адміністратора."),
            404 => ("Сторінку не знайдено", "Перевірте адресу або поверніться на початкову сторінку."),
            405 => ("Спосіб запиту не підтримується", "Скористайтеся кнопкою у відповідній формі."),
            500 => ("Помилка сервера", "Перевірте стан операції перед повторною спробою."),
            _ => ("Не вдалося виконати запит", "Поверніться на початкову сторінку й спробуйте знову.")
        };
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync($"""
            <!doctype html><html lang="uk"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{status} · SmartLighting</title><link href="/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet">
            <link href="/css/site.css" rel="stylesheet"><header><a class="navbar-brand" href="/"><img width="36" src="/streetlight.svg" alt=""> SmartLighting</a></header>
            <main class="login-card"><strong>{status}</strong><h1>{title}</h1><p>{help}</p><a class="btn btn-primary" href="/">На початкову сторінку</a></main></html>
            """);
    }
}
