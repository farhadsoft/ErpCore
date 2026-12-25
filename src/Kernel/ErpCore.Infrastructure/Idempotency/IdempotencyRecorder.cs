using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// The request's recorder: the filter arms it with the held key, the route's context and its answer, and the command calls
/// <see cref="RecordAsync{TView}"/> once, inside its transaction. Unarmed — a request without a key, a message handler, an MCP tool —
/// it records nothing.
/// </summary>
internal sealed class IdempotencyRecorder(IClock clock) : IIdempotencyRecorder
{
    private Armed? _armed;

    /// <summary>Whether the command added its key row; the filter then leaves the answer to the command's transaction.</summary>
    public bool Recorded { get; private set; }

    public void Arm(HttpContext http, IdempotencyHold hold, DbContext context, Type viewType, Func<object?, IResult> answer) =>
        _armed = new Armed(http, hold, context, viewType, answer);

    public async Task RecordAsync<TView>(IIdempotencyDbContext db, TView view)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (_armed is not { } armed)
        {
            return;
        }

        if (!ReferenceEquals(db, armed.Context) || typeof(TView) != armed.ViewType)
        {
            throw new InvalidOperationException(
                $"The key of {armed.Hold.Endpoint} is answered from a {armed.ViewType.Name} on {armed.Context.GetType().Name}, "
                + $"and the command recorded a {typeof(TView).Name} on {db.GetType().Name}.");
        }

        var answer = await RenderedResult.RenderAsync(armed.Http, armed.Answer(view));
        db.IdempotencyKeys.Add(IdempotencyEntry.Answered(
            armed.Hold.TenantId,
            armed.Hold.UserId,
            armed.Hold.Key,
            armed.Hold.Endpoint,
            answer.StatusCode,
            answer.Text,
            clock.UtcNow));
        Recorded = true;
    }

    private sealed record Armed(HttpContext Http, IdempotencyHold Hold, DbContext Context, Type ViewType, Func<object?, IResult> Answer);
}
