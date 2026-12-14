using Madarik.Domain.Common;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Madarik.Application.Common.Caching;

/// <summary>
/// Marks a command that changes what visitors see (catalog, course page, blog, instructors, reviews, student counts...).
/// After its handler succeeds, <see cref="PublicCacheInvalidationBehavior{TMessage, TResponse}"/> clears the public cache once.
/// Clearing happens in one place: if each controller did it, a new command would be forgotten and the page would stay stale.
/// </summary>
public interface IInvalidatesPublicCache;

/// <summary>A command result that says whether anything really changed; a "nothing changed" result does not clear the public cache.</summary>
public interface ICommandOutcome
{
    bool Changed { get; }
}

/// <summary>Clears the public cache: the HTML stored for visitors and the HybridCache data tagged "public" (on every server).</summary>
public interface IPublicCacheInvalidator
{
    Task InvalidatePublicAsync(CancellationToken ct = default);
}

/// <summary>
/// After the handler returns successfully for a command that carries <see cref="IInvalidatesPublicCache"/>: clears the public cache.
/// A failure to clear is logged and does not fail the command. A validation failure, an exception from the handler, or a failed result (failed Result, false, <see cref="ICommandOutcome"/> with no change) clears nothing.
/// </summary>
public sealed class PublicCacheInvalidationBehavior<TMessage, TResponse>(
    IPublicCacheInvalidator invalidator,
    ILogger<PublicCacheInvalidationBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, CancellationToken cancellationToken, MessageHandlerDelegate<TMessage, TResponse> next)
    {
        var response = await next(message, cancellationToken);
        if (message is IInvalidatesPublicCache && Changed(response))
        {
            // The change was already saved: failing to clear the cache (for example Redis is down) must not turn its success into an error page.
            // The worst case is a stale public page until its cache time ends.
            // Not the request's token: the change is committed, so a visitor closing the tab now must neither skip the
            // eviction nor turn the saved change into a cancellation error.
            try
            {
                await invalidator.InvalidatePublicAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Public cache invalidation failed after {Command}; cached pages may be stale until they expire.", typeof(TMessage).Name);
            }
        }
        return response;
    }

    private static bool Changed(TResponse response) => response switch
    {
        null => false, // "not found" (DeleteCourseReviewCommand)
        Result result => result.IsSuccess,
        bool done => done,
        ICommandOutcome outcome => outcome.Changed,
        _ => true
    };
}
