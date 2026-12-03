using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public sealed class FailingSmsSender : ISmsSender
{
    public const string InternalErrorMessage =
        "SIMULATED_INTERNAL_SMS_PROVIDER_FAILURE";

    public Task SendOtpAsync(
        string phoneE164,
        string code,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        throw new InvalidOperationException(
            InternalErrorMessage);
    }
}