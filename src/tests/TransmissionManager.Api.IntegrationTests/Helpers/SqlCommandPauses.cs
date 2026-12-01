using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace TransmissionManager.Api.IntegrationTests.Helpers;

internal sealed class SqlCommandPauses : DbCommandInterceptor
{
    private readonly Lock _lock = new();
    private readonly List<(string Statement, RequestPause Pause)> _pending = [];
    private readonly List<RequestPause> _pauses = [];

    /// <summary>
    /// Holds the next command whose text starts with <paramref name="statement"/>, such as <c>DELETE</c>,
    /// before it is executed.
    /// </summary>
    public RequestPause PauseOn(string statement)
    {
        var pause = new RequestPause();
        lock (_lock)
        {
            _pending.Add((statement, pause));
            _pauses.Add(pause);
        }

        return pause;
    }

    public void ReleaseAll()
    {
        lock (_lock)
        {
            foreach (var pause in _pauses)
                pause.Release();
        }
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await HoldIfPausedAsync(command, cancellationToken).ConfigureAwait(false);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await HoldIfPausedAsync(command, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task HoldIfPausedAsync(DbCommand command, CancellationToken cancellationToken)
    {
        RequestPause? pause = null;
        lock (_lock)
        {
            var text = command.CommandText.AsSpan().TrimStart();
            for (var i = 0; i < _pending.Count; i++)
            {
                if (text.StartsWith(_pending[i].Statement, StringComparison.OrdinalIgnoreCase))
                {
                    pause = _pending[i].Pause;
                    _pending.RemoveAt(i);
                    break;
                }
            }
        }

        if (pause is not null)
            await pause.HoldAsync(cancellationToken).ConfigureAwait(false);
    }
}
