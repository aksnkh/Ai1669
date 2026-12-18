namespace CallCenter.Domain.Entities;

public sealed record CityCorrection(int Id, string Heard, int CityId, bool InSentences);
