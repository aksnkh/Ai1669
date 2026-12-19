using CallCenter.Infrastructure.Streaming;
using System.Net;
using System.Text.Json;
using CallCenter.Application.Abstractions;
using CallCenter.Application.DTOs;
using CallCenter.Application.UseCases;
using CallCenter.Application.Services;
using CallCenter.Infrastructure.Repositories;
using CallCenter.Configuration;
using CallCenter.Infrastructure.OpenAI;
using Microsoft.Extensions.Options;

static double FilterRatio(int hz, int amplitude)
{
    var filter = new TelephoneFilter(new(true, 0, 0.65));
    double before = 0, after = 0;
    for (int frame = 0; frame < 50; frame++)
    {
        var input = new byte[320];
        for (int i = 0; i < 160; i++)
            BitConverter.TryWriteBytes(input.AsSpan(i * 2), (short)(amplitude * Math.Sin(Math.Tau * hz * (160 * frame + i) / 8000)));
        var output = filter.Process(input);
        if (output.Length != input.Length || !ReferenceEquals(input, new TelephoneFilter(InputProfile.Default).Process(input)))
            throw new InvalidOperationException("PCM timing or bypass changed");
        if (frame < 20) continue;
        for (int i = 0; i < 320; i += 2)
        {
            before += Math.Pow(BitConverter.ToInt16(input, i), 2);
            after += Math.Pow(BitConverter.ToInt16(output, i), 2);
        }
    }
    return Math.Sqrt(after / before);
}

var humRatio = FilterRatio(50, 2000);
var voiceRatio = FilterRatio(1000, 2000);
var quietRatio = FilterRatio(1000, 90);
Console.WriteLine($"620 filter ratios: hum={humRatio:F3}, speech band={voiceRatio:F3}, quiet={quietRatio:F3}");
if (humRatio > 0.15 || voiceRatio is < 0.95 or > 1.05 || quietRatio > 0.3)
    throw new InvalidOperationException("Unexpected filter response");
using (var capture = new InputSample())
{
    var turn = Guid.NewGuid();
    capture.Arm(true);
    if (capture.Begin(Guid.NewGuid(), false) || !capture.Begin(turn,true))
        throw new InvalidOperationException("Wrong recording target");
    capture.Clear();
    capture.Arm(false);
    capture.Append(turn, new byte[320], new byte[960]);
    capture.Finish(turn);
    if (capture.State != "city" || capture.Read(turn, false) != null)
        throw new InvalidOperationException("Cancelled recording resurfaced");
}

DeviceCoverage[] catalog = [new("کولر", false), new("کولر گازی", true), new("یخچال", true), new("لباسشویی", false)];
foreach (var (phrase, expectedDevice) in new[]
{
    ("دستگاهم کولر گازیه", "کولر گازی"),
    ("كولر‌گازی", "کولر گازی"),
    ("یخچالم خراب شده", "یخچال"),
    ("دستگاهم یخچالمه", "یخچال"),
    ("یخچالمون روشن نمیشه", "یخچال"),
    ("ماشین لباس شویی", "لباسشویی"),
    ("یخچالی", ""),
    ("هیچکدام", "")
})
{
    if (string.Join(",", PersianDeviceMatcher.Find(phrase, catalog).Select(x => x.Name)) != expectedDevice)
        throw new InvalidOperationException($"Unexpected device for {phrase}");
}
if (PersianDeviceMatcher.Find("کولر و یخچال", catalog).Length != 2)
    throw new InvalidOperationException("Expected two devices.");
if (PersianDeviceMatcher.Find("لباس شوییمون", [new("ماشین لباسشویی", true)]).Length != 1)
    throw new InvalidOperationException("Short appliance name was lost.");
DeviceCoverage[] appliances = [new("ماشین ظرفشویی", true, 1), new("ماشین لباسشویی", false, 2)];
foreach (string phrase in new[] { "ذرشوی", "زرفشویی", "ظرف شوی", "ذرشوی دارم" })
    if (PersianDeviceMatcher.Suggest(phrase, appliances)?.Id != 1)
        throw new InvalidOperationException($"Missing dishwasher suggestion for {phrase}");
foreach (string phrase in new[] { "ضروری دارم", "شویی", "نه", "ظرفشویی و لباسشویی" })
    if (PersianDeviceMatcher.Suggest(phrase, appliances) != null)
        throw new InvalidOperationException($"Unsafe device suggestion for {phrase}");
if (PersianDeviceMatcher.Suggest("ذرشوی", [.. appliances, new("ظرفشویی", false, 3)]) != null)
    throw new InvalidOperationException("Ambiguous suggestions must be ignored.");
if (PersianDeviceMatcher.Find("ظرف شویی", appliances).Single().Id != 1 ||
    !PersianDeviceMatcher.Vocabulary(appliances).Contains("ظرفشویی"))
    throw new InvalidOperationException("Missing short dishwasher name.");
Console.WriteLine("Device matching checks passed.");

var matcher = new PersianCityMatcher();
var cities = await new InMemoryCityRepository().GetCitiesAsync(CancellationToken.None);
foreach (var (sentence, expected) in new[]
{
    ("سلام، از تهران تماس می‌گیرم.", "تهران"),
    ("تهران", "تهران"),
    ("من تهرانم", "تهران"),
    ("ما بندر عباسیم", "بندرعباس"),
    ("از شیراز تماس گرفتم", "شیراز"),
    ("شیرازه", ""),
    ("از تبریز تماس می‌گیرم", "")
})
{
    if (string.Join(",", matcher.Find(sentence, cities).Select(city => city.CityName)) != expected)
        throw new InvalidOperationException($"Unexpected city for {sentence}");
}
if (matcher.KeepMentionedNames("از تبریز تماس می‌گیرم", ["شیراز"]).Count != 0)
    throw new InvalidOperationException("Accepted an unmentioned city.");
Console.WriteLine("City matching checks passed.");

var ruleStore = new MemoryCorrectionStore();
var rules = new ManageCorrections(ruleStore, new InMemoryCityRepository(), matcher);
await rules.SaveAsync(0, "گيراد", 3, true, default);
await rules.SaveAsync(0, "ایراد", 3, false, default);
if (rules.Match("گیراد!")?.CityName != "شیراز"
    || rules.Match("سلام، من از گیراد تماس می‌گیرم.")?.CityName != "شیراز"
    || rules.Match("یخچالم ایراد داره") != null || rules.Match("از ایراد تماس میگیرم") != null
    || rules.Match("تهران و گیراد") != null || rules.Match("هرات") != null)
    throw new InvalidOperationException("City correction context failed.");
try
{
    await rules.SaveAsync(0, "تهران", 3, false, default);
    throw new InvalidOperationException("Known city was overridden.");
}
catch (ArgumentException) { }
try
{
    await rules.SaveAsync(0, "گیراد.", 2, false, default);
    throw new InvalidOperationException("Repeated correction accepted.");
}
catch (DuplicateCorrectionException) { }
await rules.SaveAsync(1, "گیراد", 2, false, default);
if (rules.Match("گیراد")?.CityName != "تهران" || !await rules.DeleteAsync(1, default)
    || rules.Match("گیراد") != null)
    throw new InvalidOperationException("Correction update or removal failed.");
Console.WriteLine("City correction checks passed.");

var history = new VoiceHistory(true);
var disabled = new VoiceHistory(false);
for (var i = 0; i < 21; i++)
{
    var entry = new VoiceRequest(Guid.NewGuid(), DateTimeOffset.UtcNow, "متن", "تشخیص شهر");
    history.Publish(entry);
    history.Publish(entry with { Total = i });
    disabled.Publish(entry);
}
var recent = history.Snapshot();
if (recent.Length != 20 || recent[0].Total != 20 || recent[^1].Total != 1 || disabled.Snapshot().Length != 0)
    throw new InvalidOperationException("Request history retention failed.");

var store = new MemoryDeviceStore();
var service = new ManageDevices(store);
await service.SaveAsync(null, " یخچال ", true, default);
var device = (await store.ListAsync(default)).Single();
if (device.Name != "یخچال" || !device.Active)
    throw new InvalidOperationException("Device creation failed.");
try
{
    await service.SaveAsync(null, "یخچال", false, default);
    throw new InvalidOperationException("Duplicate device accepted.");
}
catch (DuplicateDeviceException) { }
if (!await service.SaveAsync(device.Id, "تلویزیون", false, default)
    || (await store.ListAsync(default)).Single() is not { Name: "تلویزیون", Active: false }
    || !await store.DeleteAsync(device.Id, default) || (await store.ListAsync(default)).Count != 0)
    throw new InvalidOperationException("Device update or deletion failed.");
Console.WriteLine("Request history and device checks passed.");

using var sample = new TestRecording();
var wav = new byte[48];
"RIFF"u8.CopyTo(wav);
"WAVE"u8.CopyTo(wav.AsSpan(8));
using var stream = new MemoryStream(wav);
var upload = new AudioUpload(stream, "call.wav", "audio/wav");
var id = Guid.NewGuid();
await sample.CaptureAsync(id, upload, default);
if (sample.Read(id) != null) throw new InvalidOperationException("Sample captured without consent.");
sample.Arm();
await sample.CaptureAsync(id, upload, default);
await sample.CaptureAsync(Guid.NewGuid(), upload, default);
if (stream.Position != 0 || sample.Read(id)?.SequenceEqual(wav) != true)
    throw new InvalidOperationException("Test recording changed the input or captured a second attempt.");
sample.Clear();
if (sample.Read(id) != null) throw new InvalidOperationException("Sample deletion failed.");
Console.WriteLine("One-shot WAV checks passed.");

using var http = new HttpClient(new SpeechHandler()) { BaseAddress = new Uri("https://example.invalid/") };
var speech = new OpenAiSpeechClient(http, Options.Create(new OpenAiOptions { ApiKey = "test" }));
await speech.SynthesizeAsync("آچار، آچار سرویس، خدمات، توی تهران خدمات داریم. خدماتی خَدَمات", CancellationToken.None);
Console.WriteLine("Speech request checks passed.");

using var sttHttp = new HttpClient(new TranscriptionHandler()) { BaseAddress = new Uri("https://example.invalid/") };
var stt = new OpenAiSpeechClient(sttHttp, Options.Create(new OpenAiOptions { ApiKey = "test" }));
var phone = new byte[16364];
Convert.FromHexString("52494646E43F000057415645666D74201000000001000100401F0000803E00000200100064617461C03F0000").CopyTo(phone, 0);
for (int i = 44; i < phone.Length; i += 2) phone[i] = 8;
phone[12000] = 249;
async Task<string> Transcribe(byte[] data)
{
    using var input = new MemoryStream(data);
    return await stt.TranscribeAsync(new AudioUpload(input, "call.wav", "audio/wav"), default);
}
if (await Transcribe(phone) != "") throw new InvalidOperationException("Near-silence reached STT.");
phone[^1] = 16;
if (await Transcribe(phone) != "تهران") throw new InvalidOperationException("Short speech discarded.");
if (await Transcribe(phone[..50]) != "تهران") throw new InvalidOperationException("Truncated WAV assumed silent.");
Console.WriteLine("Telephone silence checks passed.");

sealed class TranscriptionHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var file = ((MultipartFormDataContent)request.Content!).First();
        var bytes = await file.ReadAsByteArrayAsync(token);
        if (!bytes.AsSpan().StartsWith("RIFF"u8)) throw new InvalidOperationException("Missing WAV header.");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(new { text = "تهران" }) };
    }
}

sealed class SpeechHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var body = json.RootElement;
        if (request.RequestUri!.AbsolutePath != "/audio/speech" ||
            body.GetProperty("input").GetString() != "آچار، آچارْ سرویس، خَدَمات، توی تهران خَدَمات داریم. خدماتی خَدَمات" ||
            !body.GetProperty("instructions").GetString()!.Contains("بدون کسرهٔ اضافه") ||
            body.GetProperty("voice").GetString() != "nova" ||
            body.GetProperty("speed").GetDouble() != 1.18 ||
            !body.GetProperty("instructions").GetString()!.Contains("فارسی معیار ایران"))
            throw new InvalidOperationException("Unexpected Persian speech request.");

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) };
    }
}
