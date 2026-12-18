using System.Net;
using System.Text.Json;
using CallCenter.Application.Services;
using CallCenter.Infrastructure.Repositories;
using CallCenter.Configuration;
using CallCenter.Infrastructure.OpenAI;
using Microsoft.Extensions.Options;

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

using var http = new HttpClient(new SpeechHandler()) { BaseAddress = new Uri("https://example.invalid/") };
var speech = new OpenAiSpeechClient(http, Options.Create(new OpenAiOptions { ApiKey = "test" }));
await speech.SynthesizeAsync("آچار، آچار سرویس، خدمات، توی تهران خدمات داریم. خدماتی خَدَمات", CancellationToken.None);
Console.WriteLine("Speech request checks passed.");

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
