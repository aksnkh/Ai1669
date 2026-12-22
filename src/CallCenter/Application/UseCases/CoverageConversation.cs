using System.Data.Common;
using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Domain.Entities;
using CallCenter.Domain.Enums;

namespace CallCenter.Application.UseCases;

public sealed record TurnReply(string Status, string Message, string? City, bool Finished,
    string? Device = null, string? Correction = null);

// One scope per AudioSocket call. Each question has its own three attempts.
public sealed class CoverageConversation(CheckVoiceCoverage coverage, ManageCorrections corrections,
    ICityRepository cities, ICityCoverageStore store, ManageDeviceCorrections deviceRules,
    ILogger<CoverageConversation> logger)
{
    public ServiceCity? City { get; private set; }
    public string DeviceHints { get; private set; } = "";
    private int attempts;
    private DeviceCoverage? pending;
    public bool Confirming => pending != null;

    public async Task<TurnReply> RespondAsync(string transcript, CancellationToken token)
    {
        var reply = await EvaluateAsync(transcript, token);
        if (!reply.Finished) return reply;

        var closing = reply is { Status: "Active", City: not null, Device: not null }
            ? "برای ادامه شما رو به همکارم وصل می‌کنم."
            : "خدا حافظ.";
        return reply with { Message = $"{reply.Message} {closing}" };
    }

    private async Task<TurnReply> EvaluateAsync(string transcript, CancellationToken token)
    {
        var candidate = pending;
        pending = null;
        if (candidate == null) attempts++;
        var text = transcript.Trim();
        if (text.Length == 0)
            return Retry("NoSpeech", City == null
                ? "صداتون رو واضح نشنیدم. می‌شه دوباره اسم شهر رو بگید؟"
                : "صداتون رو واضح نشنیدم. می‌شه دوباره اسم دستگاه رو بگید؟");
        try
        {
            if (City is { } selected)
            {
                var devices = await store.DevicesForCityAsync(selected.CityId, token);
                if (devices.Length == 0) return Unavailable();
                if (candidate != null)
                {
                    var answer = PersianCityMatcher.Normalize(text);
                    if (answer is "بله" or "آره" or "اره" or "درسته" or "بله درسته" or "همونه" or "آره همونه")
                    {
                        var confirmed = devices.FirstOrDefault(d => d.Id == candidate.Id && d.Name == candidate.Name);
                        if (confirmed == null) return Unavailable();
                        return Result(selected, confirmed, null);
                    }
                    if (answer is "نه" or "خیر" or "اشتباهه" or "نه اشتباهه")
                        return Retry("UnknownDevice", "ببخشید، لطفاً اسم کامل دستگاه رو بگید.");
                    if (answer.Split(' ').Any(word => word is "نه" or "خیر" or "نیست" or "اشتباهه"))
                        return Retry("UnknownDevice", "لطفاً اسم کامل دستگاه رو بگید.");
                }
                var matches = PersianDeviceMatcher.Find(text, devices);
                DeviceCoverage? corrected = null;
                if (matches.Length == 0 && candidate == null)
                {
                    try { corrected = await deviceRules.MatchAsync(text, devices, token); }
                    catch (DbException ex) when (!token.IsCancellationRequested)
                    {
                        logger.LogWarning("Device corrections unavailable ({Type}). Check script 04.", ex.GetType().Name);
                    }
                }
                if (matches.Length == 0 && corrected == null && candidate == null &&
                    PersianDeviceMatcher.Suggest(text, devices) is { } suggestion)
                {
                    pending = suggestion;
                    return new("ConfirmDevice", $"منظورتون {suggestion.Name} هست؟ لطفاً بله یا خیر بگید.",
                        selected.CityName, false);
                }
                if (matches.Length == 0 && corrected == null)
                    return Retry("UnknownDevice", "اسم دستگاه رو متوجه نشدم. می‌شه فقط اسم دستگاه رو بگید؟");
                if (matches.Length > 1)
                    return Retry("MultipleDevices", "چند تا دستگاه شنیدم. لطفاً فقط اسم یک دستگاه رو بگید.");
                return Result(selected, corrected ?? matches[0], corrected?.Name);
            }

            var correction = corrections.Match(text);
            var (status, reply, name) = await coverage.GetReplyAsync(correction?.CityName ?? text, token);
            if (status == CoverageStatus.Inactive)
                return new("Inactive", reply, name, true, Correction: correction?.CityName);
            if (status != CoverageStatus.Active) return Retry(status.ToString(), reply);

            City = (await cities.GetCitiesAsync(token)).FirstOrDefault(c => c.CityName == name && c.IsActive);
            if (City == null) return Unavailable();
            var catalog = await store.DevicesForCityAsync(City.CityId, token);
            if (catalog.Length == 0) return Unavailable();
            DeviceHints = string.Join("، ", PersianDeviceMatcher.Vocabulary(catalog).Take(40));
            if (DeviceHints.Length > 600) DeviceHints = DeviceHints[..600];
            attempts = 0;
            return new("AwaitingDevice", "بفرمایید، دستگاه شما چیه؟", name, false, Correction: correction?.CityName);
        }
        catch (DbException ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("620 coverage lookup failed: {Type}", ex.GetType().Name);
            return Unavailable();
        }
    }

    private static TurnReply Result(ServiceCity city, DeviceCoverage device, string? correction)
    {
        var message = device.Covered
            ? $"بله، برای {device.Name} توی {city.CityName} خدمات داریم."
            : $"متأسفانه برای {device.Name} توی {city.CityName} خدمات نداریم.";
        return new(device.Covered ? "Active" : "Inactive", message, city.CityName, true, device.Name, correction);
    }

    private TurnReply Unavailable() => new("CoverageUnavailable",
        "متأسفم، الان امکان بررسی خدمات رو ندارم. لطفاً بعداً تماس بگیرید.", City?.CityName, true);

    private TurnReply Retry(string status, string message)
    {
        if (attempts < 3) return new(status, message, City?.CityName, false);
        var subject = City == null ? "شهر" : "دستگاه";
        return new(status, $"متأسفم، نتونستم {subject} رو تشخیص بدم. لطفاً دوباره تماس بگیرید.",
            City?.CityName, true);
    }
}
