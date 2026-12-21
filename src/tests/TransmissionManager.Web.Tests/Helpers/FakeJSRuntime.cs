using Microsoft.JSInterop;

namespace TransmissionManager.Web.Tests.Helpers;

#pragma warning disable BL0016 // JS interop call not guarded with try/catch - counts any call to a member of an IJSRuntime implementation, and this fake's calls to itself never reach JavaScript
internal sealed class FakeJSRuntime : IJSRuntime
{
    public Dictionary<string, string?> Storage { get; } = new(StringComparer.Ordinal);

    public bool IsStorageBlocked { get; init; }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        if (IsStorageBlocked && identifier.StartsWith("localStorage.", StringComparison.Ordinal))
        {
            return ValueTask.FromException<TValue>(new JSException(
                "Failed to read the 'localStorage' property from 'Window': Access is denied for this document."));
        }

        switch (identifier)
        {
            case "localStorage.getItem":
                _ = Storage.TryGetValue(Key(args), out var value);
                return ValueTask.FromResult((TValue)(object?)value!);

            case "localStorage.setItem":
                Storage[Key(args)] = args![1] as string;
                return default;

            default:
                throw new NotSupportedException($"Unexpected JavaScript call '{identifier}'.");
        }
    }

    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier,
        CancellationToken cancellationToken,
        object?[]? args)
    {
        return InvokeAsync<TValue>(identifier, args);
    }

    private static string Key(object?[]? args)
    {
        return (string)args![0]!;
    }
}
#pragma warning restore BL0016
