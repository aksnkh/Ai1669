using System.Net;
using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;

namespace CallCenter.Controllers;

public static class DashboardEndpoints
{
    public sealed record DeviceInput(string? Name, bool Active);

    public static void MapDashboard(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return;
        var panel = app.MapGroup("/dashboard").ExcludeFromDescription();
        panel.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Frame-Options"] = "DENY";
            var ip = http.Connection.RemoteIpAddress;
            if (ip is null || !IPAddress.IsLoopback(ip)
                || http.Request.Host.Host.ToLowerInvariant() is not ("localhost" or "127.0.0.1" or "[::1]")
                || (!HttpMethods.IsGet(http.Request.Method) && http.Request.Headers["X-Dashboard"] != "1"))
                return Results.NotFound();
            return await next(context);
        });
        panel.MapGet("/", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "Dashboard", "index.html"), "text/html; charset=utf-8"));
        panel.MapGet("/api/live", (VoiceHistory history, TestRecording recording, HttpResponse response) =>
        {
            response.Headers["X-Test-Recording"] = recording.State;
            return history.Snapshot();
        });
        panel.MapPost("/api/sample", (TestRecording recording) => { recording.Arm(); return Results.NoContent(); });
        panel.MapDelete("/api/sample", (TestRecording recording) => { recording.Clear(); return Results.NoContent(); });
        panel.MapGet("/api/sample/{id:guid}", (Guid id, TestRecording recording, HttpResponse response) =>
        {
            response.Headers["X-Content-Type-Options"] = "nosniff";
            return recording.Read(id) is { } bytes
                ? Results.File(bytes, "audio/wav", enableRangeProcessing: true) : Results.NotFound();
        });
        panel.MapGet("/api/cities", (ICityRepository cities, CancellationToken token) => cities.GetCitiesAsync(token));
        panel.MapGet("/api/devices", async (IDeviceStore devices, CancellationToken token) =>
            Results.Ok(new { devices.Persistent, items = await devices.ListAsync(token) }));
        panel.MapPost("/api/devices", (DeviceInput input, ManageDevices service, CancellationToken token) =>
            Save(service, null, input, token));
        panel.MapPut("/api/devices/{id:int}", (int id, DeviceInput input, ManageDevices service, CancellationToken token) =>
            Save(service, id, input, token));
        panel.MapDelete("/api/devices/{id:int}", async (int id, IDeviceStore devices, CancellationToken token) =>
            await devices.DeleteAsync(id, token) ? Results.NoContent() : Results.NotFound());
    }

    private static async Task<IResult> Save(ManageDevices service, int? id, DeviceInput input, CancellationToken token)
    {
        try
        {
            return await service.SaveAsync(id, input.Name, input.Active, token)
                ? Results.NoContent() : Results.NotFound();
        }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: 400); }
        catch (DuplicateDeviceException) { return Results.Problem("این نام قبلاً ثبت شده است.", statusCode: 409); }
    }
}
