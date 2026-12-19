using CallCenter.Controllers;
using System.Threading.RateLimiting;
using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;
using CallCenter.Configuration;
using CallCenter.Infrastructure.OpenAI;
using CallCenter.Infrastructure.Repositories;
using CallCenter.Middleware;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<SpeakerSettings>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SpeakerSettings>());
builder.Services.AddSingleton<CallCenter.Infrastructure.Streaming.ReplyIntros>();

if (builder.Configuration.GetValue<bool>("Streaming620:Enabled"))
    builder.Services.AddHostedService<CallCenter.Infrastructure.Streaming.AudioSocketServer>();

builder.Services.AddControllers();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("realtime", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1)
        }));
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.Configure<OpenAiOptions>(builder.Configuration.GetSection("OpenAI"));
builder.Services.AddHttpClient<OpenAiSpeechClient>((services, client) =>
{
    var baseUrl = services.GetRequiredService<IConfiguration>()["OpenAI:BaseUrl"]
        ?? "https://api.openai.com/v1/";
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/", UriKind.Absolute);
    client.Timeout = TimeSpan.FromMinutes(2);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ISpeechTranscriber>(services => services.GetRequiredService<OpenAiSpeechClient>());
builder.Services.AddScoped<IIranianCityRecognizer>(services => services.GetRequiredService<OpenAiSpeechClient>());
builder.Services.AddScoped<ISpeechSynthesizer>(services => services.GetRequiredService<OpenAiSpeechClient>());
builder.Services.AddScoped<CoverageConversation>();
builder.Services.AddSingleton<ManageCities>();
builder.Services.AddSingleton<ICityRepository>(sp => sp.GetRequiredService<ManageCities>());
builder.Services.AddSingleton<PersianCityMatcher>();
builder.Services.AddScoped<CheckVoiceCoverage>();
builder.Services.AddSingleton<TestRecording>();
builder.Services.AddSingleton<CallCenter.Infrastructure.Streaming.InputSettings>();
builder.Services.AddSingleton<CallCenter.Infrastructure.Streaming.InputSample>();
builder.Services.AddSingleton(new VoiceHistory(builder.Environment.IsDevelopment()));
var coverageDb = builder.Configuration.GetConnectionString("Coverage");
if (string.IsNullOrWhiteSpace(coverageDb))
    builder.Services.AddSingleton<ICityCoverageStore, MemoryCityCoverageStore>();
else
    builder.Services.AddSingleton<ICityCoverageStore>(new SqlCityCoverageStore(coverageDb));
builder.Services.AddSingleton<IDeviceStore>(string.IsNullOrWhiteSpace(coverageDb)
    ? new MemoryDeviceStore() : new SqlDeviceStore(coverageDb));
builder.Services.AddScoped<ManageDevices>();
builder.Services.AddSingleton<ICorrectionStore>(string.IsNullOrWhiteSpace(coverageDb)
    ? new MemoryCorrectionStore() : new SqlCorrectionStore(coverageDb));
builder.Services.AddSingleton<ManageCorrections>();
if (string.IsNullOrWhiteSpace(coverageDb))
    builder.Services.AddSingleton<IDeviceCorrectionStore, MemoryDeviceCorrectionStore>();
else
    builder.Services.AddSingleton<IDeviceCorrectionStore>(new SqlDeviceCorrectionStore(coverageDb));
builder.Services.AddSingleton<ManageDeviceCorrections>();
if (!string.IsNullOrWhiteSpace(coverageDb)) builder.Services.AddHostedService<CorrectionLoader>();

var app = builder.Build();

if (args is ["--generate-greeting", var outputPath])
{
    const string greeting = Speaker.Greeting;
    await using var scope = app.Services.CreateAsyncScope();
    var speech = scope.ServiceProvider.GetRequiredService<ISpeechSynthesizer>();
    var audio = await speech.SynthesizeAsync(greeting, CancellationToken.None);
    await File.WriteAllBytesAsync(outputPath, audio);
    Console.WriteLine(Path.GetFullPath(outputPath));
    return;
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.MapControllers();
app.MapDashboard();
app.Run();
