using CallCenter.Infrastructure.Repositories;
using System.Net;
using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;
using CallCenter.Infrastructure.OpenAI;
using CallCenter.Infrastructure.Streaming;

namespace CallCenter.Controllers;

public static class DashboardEndpoints
{
    public sealed record CityInput(string? CityName, bool? IsActive, int[]? DeviceIds);
    public sealed record DeviceInput(string? Name, bool Active);
    public sealed record IntroInput(bool Enabled);
    public sealed record CorrectionInput(string? Heard, int CityId, bool InSentences);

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
        panel.MapGet("/", () => Results.Redirect("http://127.0.0.1:4200/"));
        panel.MapGet("/api/speakers", (SpeakerSettings settings, ReplyIntros intros) =>
        {
            var current = settings.Current;
            return Results.Ok(new { current, settings.Persistent, settings.Ready, greetingsReady = intros.GreetingsReady(current) });
        });
        panel.MapPost("/api/speakers/preview", async (Speaker value, OpenAiSpeechClient speech, CancellationToken ct) =>
        {
            if (!value.Valid()) return Results.BadRequest();
            return Results.File(await speech.RenderAsync(Speaker.Greeting, ct, value), "audio/mpeg");
        });
        panel.MapPut("/api/speakers", async (Speaker value, SpeakerSettings settings, ReplyIntros intros,
            OpenAiSpeechClient speech, CancellationToken ct) =>
        {
            if (!value.Valid()) return Results.BadRequest();
            if (!settings.Ready) return Results.Problem(statusCode: 503, detail: "جدول تنظیمات گوینده در دسترس نیست.");
            await intros.ConfigureAsync(value, speech, ct);
            return Results.Ok(value);
        });
        panel.MapGet("/api/intros", (ReplyIntros intros) => Results.Ok(intros.State()));
        panel.MapPut("/api/intros", async (IntroInput input, ReplyIntros intros,
            OpenAiSpeechClient speech, CancellationToken token) =>
        {
            await intros.SetAsync(input.Enabled, speech, token);
            return Results.Ok(intros.State());
        });
        panel.MapGet("/api/intros/{index:int}", (int index, ReplyIntros intros) =>
            intros.Preview(index) is string path ? Results.File(path, "audio/wav", enableRangeProcessing: true)
                : Results.NotFound());
        panel.MapGet("/api/input620", (InputSettings settings) => Results.Ok(settings.Current));
        panel.MapPut("/api/input620", (InputProfile value, InputSettings settings) =>
        {
            if (!value.Valid()) return Results.Problem("مقادیر تنظیم صدا معتبر نیست.", statusCode: 400);
            settings.Save(value);
            return Results.Ok(value);
        });
        panel.MapPost("/api/sample620/{stage}", (string stage, InputSample sample) =>
        {
            if (stage is not ("city" or "device")) return Results.BadRequest();
            sample.Arm(stage == "device");
            return Results.NoContent();
        });
        panel.MapDelete("/api/sample620", (InputSample sample) => { sample.Clear(); return Results.NoContent(); });
        panel.MapGet("/api/sample620/{id:guid}/{track}", (Guid id, string track, InputSample sample, HttpResponse response) =>
        {
            response.Headers["X-Content-Type-Options"] = "nosniff";
            return track is "raw" or "sent" && sample.Read(id, track == "sent") is { } bytes
                ? Results.File(bytes, "audio/wav", enableRangeProcessing: true) : Results.NotFound();
        });
        panel.MapGet("/api/live", (VoiceHistory history, TestRecording recording, InputSample sample, HttpResponse response) =>
        {
            response.Headers["X-Test-Recording"] = recording.State;
            response.Headers["X-620-Recording"] = sample.State;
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
        panel.MapGet("/api/city-coverage", async (ManageCities cities, IDeviceStore devices, CancellationToken ct) =>
            Results.Ok(new { devices.Persistent, items = await cities.ListAsync(ct), devices = await devices.ListAsync(ct) }));
        panel.MapPost("/api/cities", (CityInput value, ManageCities cities, ManageCorrections rules, CancellationToken ct) =>
            ChangeCity(rules, () => cities.SaveAsync(0, value.CityName, value.IsActive, value.DeviceIds, ct), ct));
        panel.MapPut("/api/cities/{id:int:min(1)}", (int id, CityInput value, ManageCities cities, ManageCorrections rules, CancellationToken ct) =>
            ChangeCity(rules, () => cities.SaveAsync(id, value.CityName, value.IsActive, value.DeviceIds, ct), ct));
        panel.MapDelete("/api/cities/{id:int:min(1)}", (int id, ManageCities cities, ManageCorrections rules, CancellationToken ct) =>
            ChangeCity(rules, () => cities.DeleteAsync(id, ct), ct));
        panel.MapGet("/api/device-corrections", async (IDeviceCorrectionStore rules, IDeviceStore devices, CancellationToken ct) =>
            Results.Ok(new { devices.Persistent, items = await rules.ListAsync(ct) }));
        panel.MapPost("/api/device-corrections", (DeviceCorrection rule, ManageDeviceCorrections service, CancellationToken ct) =>
            SaveDeviceRule(service, rule with { Id = 0 }, ct));
        panel.MapPut("/api/device-corrections/{id:int:min(1)}", (int id, DeviceCorrection rule, ManageDeviceCorrections service, CancellationToken ct) =>
            SaveDeviceRule(service, rule with { Id = id }, ct));
        panel.MapDelete("/api/device-corrections/{id:int:min(1)}", async (int id, IDeviceCorrectionStore rules, CancellationToken ct) =>
            await rules.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        panel.MapGet("/api/corrections", async (ManageCorrections rules, IDeviceStore devices, CancellationToken token) =>
            Results.Ok(new { devices.Persistent, items = await rules.RefreshAsync(token) }));
        panel.MapPost("/api/corrections", (CorrectionInput input, ManageCorrections rules, CancellationToken token) =>
            SaveCorrection(rules, 0, input, token));
        panel.MapPut("/api/corrections/{id:int:min(1)}", (int id, CorrectionInput input, ManageCorrections rules, CancellationToken token) =>
            SaveCorrection(rules, id, input, token));
        panel.MapDelete("/api/corrections/{id:int:min(1)}", async (int id, ManageCorrections rules, CancellationToken token) =>
            await rules.DeleteAsync(id, token) ? Results.NoContent() : Results.NotFound());
        panel.MapGet("/api/devices", async (IDeviceStore devices, CancellationToken token) =>
            Results.Ok(new { devices.Persistent, items = await devices.ListAsync(token) }));
        panel.MapPost("/api/devices", (DeviceInput input, ManageDevices service, CancellationToken token) =>
            Save(service, null, input, token));
        panel.MapPut("/api/devices/{id:int}", (int id, DeviceInput input, ManageDevices service, CancellationToken token) =>
            Save(service, id, input, token));
        panel.MapDelete("/api/devices/{id:int}", async (int id, IDeviceStore devices, CancellationToken token) =>
            await devices.DeleteAsync(id, token) ? Results.NoContent() : Results.NotFound());
    }

    private static async Task<IResult> ChangeCity(ManageCorrections rules, Func<Task<bool>> write, CancellationToken ct)
    {
        try { return await rules.Change(write, ct) ? Results.NoContent() : Results.NotFound(); }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: 400); }
        catch (CoverageConflict error) { return Results.Problem(error.Message, statusCode: 409); }
    }

    private static async Task<IResult> SaveDeviceRule(ManageDeviceCorrections service, DeviceCorrection rule, CancellationToken ct)
    {
        try { return await service.SaveAsync(rule, ct) ? Results.NoContent() : Results.NotFound(); }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: 400); }
        catch (DuplicateCorrectionException)
        { return Results.Problem("این شنیدار دستگاه قبلاً ثبت شده است.", statusCode: 409); }
    }

    private static async Task<IResult> SaveCorrection(ManageCorrections rules, int id, CorrectionInput input, CancellationToken token)
    {
        try
        {
            return await rules.SaveAsync(id, input.Heard, input.CityId, input.InSentences, token)
                ? Results.NoContent() : Results.NotFound();
        }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: 400); }
        catch (DuplicateCorrectionException)
        {
            return Results.Problem("این شنیدار قبلاً ثبت شده است. آن را ویرایش کنید.", statusCode: 409);
        }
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
