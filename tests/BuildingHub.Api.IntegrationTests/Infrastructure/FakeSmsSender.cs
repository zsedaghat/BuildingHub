using System.Collections.Concurrent;
using BuildingHub.Modules.Identity.Application.Abstractions;

namespace BuildingHub.Api.IntegrationTests.Infrastructure;

public sealed class FakeSmsSender : ISmsSender
{
    private readonly ConcurrentDictionary<
        string,
        ConcurrentQueue<string>> _messages = new(
            StringComparer.Ordinal);

    public Task SendOtpAsync(
        string phoneE164,
        string code,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(
            phoneE164);

        ArgumentException.ThrowIfNullOrWhiteSpace(
            code);

        var messages = _messages.GetOrAdd(
            phoneE164,
            _ => new ConcurrentQueue<string>());

        messages.Enqueue(code);

        return Task.CompletedTask;
    }

    public string GetLatestCode(string phoneE164)
    {
        if (!_messages.TryGetValue(
                phoneE164,
                out var messages))
        {
            throw new InvalidOperationException(
                "No OTP message was found.");
        }

        var snapshot = messages.ToArray();

        if (snapshot.Length == 0)
        {
            throw new InvalidOperationException(
                "No OTP message was found.");
        }

        return snapshot[^1];
    }

    public int GetMessageCount(string phoneE164)
    {
        return _messages.TryGetValue(
            phoneE164,
            out var messages)
                ? messages.Count
                : 0;
    }

    public void Clear()
    {
        _messages.Clear();
    }
}