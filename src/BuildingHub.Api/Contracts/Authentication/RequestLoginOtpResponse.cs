namespace BuildingHub.Api.Contracts.Authentication;

public sealed record RequestLoginOtpResponse(
    bool Accepted,
    Guid? ChallengeId,
    int? RetryAfterSeconds)
{
    public override string ToString()
    {
        return $"{nameof(RequestLoginOtpResponse)} " +
               $"{{ Accepted = {Accepted} }}";
    }
}