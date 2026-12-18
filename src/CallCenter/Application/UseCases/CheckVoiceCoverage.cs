using System.Diagnostics;
using CallCenter.Application.Abstractions;
using CallCenter.Application.DTOs;
using CallCenter.Application.Services;
using CallCenter.Domain.Enums;

namespace CallCenter.Application.UseCases;

public sealed class CheckVoiceCoverage(
    ISpeechTranscriber transcriber,
    ICityRepository repository,
    PersianCityMatcher matcher,
    IIranianCityRecognizer recognizer,
    ISpeechSynthesizer synthesizer,
    VoiceHistory history,
    TestRecording recording,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<CheckVoiceCoverage> logger)
{
    public Task<VoiceCoverageReply> ExecuteAsync(AudioUpload audio, CancellationToken cancellationToken) =>
        ProcessAsync(audio, "", cancellationToken);

    public Task<VoiceCoverageReply> ExecuteTextAsync(string transcript, CancellationToken cancellationToken) =>
        ProcessAsync(null, transcript, cancellationToken);

    private async Task<VoiceCoverageReply> ProcessAsync(AudioUpload? audio, string transcript, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var entry = new VoiceRequest(Guid.NewGuid(), DateTimeOffset.UtcNow,
            audio is null ? "متن" : "صدا", "تبدیل گفتار");
        try
        {
            if (audio is not null)
            {
                history.Publish(entry);
                await recording.CaptureAsync(entry.Id, audio, token);
                transcript = await transcriber.TranscribeAsync(audio, token);
                entry = entry with { Stt = clock.ElapsedMilliseconds };
            }

            var start = clock.ElapsedMilliseconds;
            entry = entry with { Transcript = transcript, Stage = "تشخیص شهر" };
            history.Publish(entry);
            var (status, message, city) = string.IsNullOrWhiteSpace(transcript)
                ? (CoverageStatus.NoSpeech, "صداتون رو واضح نشنیدم. می‌شه دوباره بگید؟", null)
                : await GetReplyAsync(transcript, token);
            entry = entry with { Recognition = clock.ElapsedMilliseconds - start, City = city,
                Status = status.ToString(), Reply = message, Stage = "تولید صدا" };
            history.Publish(entry);
            if (environment.IsDevelopment() && configuration.GetValue<bool>("VoiceDiagnostics:Enabled"))
                logger.LogInformation("Transcript=[{Transcript}] Status={Status} Reply=[{Reply}]",
                    transcript.ReplaceLineEndings(" "), status, message);

            start = clock.ElapsedMilliseconds;
            var bytes = await synthesizer.SynthesizeAsync(message, token);
            history.Publish(entry with { Tts = clock.ElapsedMilliseconds - start,
                Total = clock.ElapsedMilliseconds, Stage = "تکمیل شد" });
            return new VoiceCoverageReply(status, bytes);
        }
        catch
        {
            history.Publish(entry with { Stage = "خطا در " + entry.Stage, Total = clock.ElapsedMilliseconds });
            throw;
        }
    }

    internal async Task<(CoverageStatus Status, string Message, string? City)> GetReplyAsync(
        string transcript, CancellationToken cancellationToken)
    {
        var cities = await repository.GetCitiesAsync(cancellationToken);
        var matches = matcher.Find(transcript, cities);
        if (matches.Count > 0)
        {
            return matches.Count == 1
                ? CityReply(matches[0].CityName, matches[0].IsActive)
                : MultipleCitiesReply();
        }

        var recognized = await recognizer.RecognizeAsync(transcript, cancellationToken);
        var mentionedCities = matcher.KeepMentionedNames(transcript, recognized);
        return mentionedCities.Count switch
        {
            0 => (CoverageStatus.UnknownCity, "اسم شهر رو متوجه نشدم. می‌شه دوباره بگید؟", null),
            1 => CityReply(mentionedCities[0], false),
            _ => MultipleCitiesReply()
        };
    }

    private static (CoverageStatus, string, string?) CityReply(string name, bool isActive) =>
        isActive
            ? (CoverageStatus.Active, $"آره، توی {name} خدمات داریم.", name)
            : (CoverageStatus.Inactive, $"نه، فعلاً توی {name} خدمات نداریم.", name);

    private static (CoverageStatus, string, string?) MultipleCitiesReply() =>
        (CoverageStatus.MultipleCities, "چند تا شهر شنیدم. می‌شه فقط اسم یه شهر رو بگید؟", null);
}
