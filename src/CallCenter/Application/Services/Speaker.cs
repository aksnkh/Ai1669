namespace CallCenter.Application.Services;

public sealed record Speaker(string Voice, decimal Speed, bool RandomPerCall)
{
    public const string Greeting = "سلام، وقتتون بخیر. به سامانه آچار سرویس خوش اومدین. بفرمایید، از کدوم شهر تماس می‌گیرین؟";
    public static readonly Speaker Default = new("nova", 1.18m, false);
    private static readonly string[] Voices = ["nova", "shimmer", "onyx"];

    public bool Valid() => Voices.Contains(Voice) && Speed is >= .75m and <= 1.50m && decimal.Round(Speed, 2) == Speed;
    public Speaker Pick() => RandomPerCall ? this with { Voice = Voices[Random.Shared.Next(Voices.Length)], RandomPerCall = false } : this;
    public IEnumerable<Speaker> Profiles() => RandomPerCall
        ? Voices.Select(v => this with { Voice = v, RandomPerCall = false }) : [this];
}
