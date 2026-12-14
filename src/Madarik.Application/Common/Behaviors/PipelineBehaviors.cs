using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentValidation;
using Madarik.Application.Common.Diagnostics;
using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Madarik.Application.Common.Behaviors;

public sealed partial class InputSanitizationPipelineBehavior<TMessage, TResponse>
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public ValueTask<TResponse> Handle(
        TMessage message,
        CancellationToken cancellationToken,
        MessageHandlerDelegate<TMessage, TResponse> next)
    {
        if (message is not null)
        {
            foreach (var prop in SanitizableProperties.For(message.GetType()))
            {
                if (prop.GetValue(message) is string rawValue && !string.IsNullOrWhiteSpace(rawValue))
                    prop.SetValue(message, WesternDigits.Normalize(InputText.StripDangerous(rawValue).Trim()));
            }
        }

        return next(message!, cancellationToken);
    }
}

/// <summary>
/// What <see cref="InputSanitizationPipelineBehavior{TMessage, TResponse}"/> removes from text: whole &lt;script&gt;
/// blocks and "javascript:". It runs before validation, on any length a form allows, so it must stay linear: the old
/// single regex backtracked over every unclosed "&lt;script" (quadratic time on a long field of them).
/// Note: the on\w+= pattern was removed because it damaged ordinary text such as "connection = 5" or students' code in notes.
/// The main XSS protection is Razor's automatic encoding plus HtmlSanitizer for rich content.
/// </summary>
public static partial class InputText
{
    private const string ScriptOpen = "<script";
    private const string ScriptClose = "</script>";

    [GeneratedRegex(@"javascript\s*:", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex JavaScriptScheme();

    public static string StripDangerous(string value)
        => JavaScriptScheme().Replace(StripScriptBlocks(value), string.Empty);

    /// <summary>
    /// Removes each "&lt;script" (not "&lt;scripts…") through the first "&lt;/script&gt;" after it, ignoring case. One pass:
    /// an opening tag with no closing tag after it ends the scan, since no later opening tag can have one either.
    /// </summary>
    internal static string StripScriptBlocks(string value)
    {
        System.Text.StringBuilder? kept = null;
        var copiedTo = 0;
        var searchFrom = 0;
        while (searchFrom < value.Length)
        {
            var open = value.IndexOf(ScriptOpen, searchFrom, StringComparison.OrdinalIgnoreCase);
            if (open < 0)
                break;

            var afterName = open + ScriptOpen.Length;
            if (afterName < value.Length && (char.IsLetterOrDigit(value[afterName]) || value[afterName] == '_'))
            {
                searchFrom = afterName;
                continue;
            }

            var close = value.IndexOf(ScriptClose, afterName, StringComparison.OrdinalIgnoreCase);
            if (close < 0)
                break;

            kept ??= new System.Text.StringBuilder(value.Length);
            kept.Append(value, copiedTo, open - copiedTo);
            copiedTo = searchFrom = close + ScriptClose.Length;
        }

        if (kept is null)
            return value;
        kept.Append(value, copiedTo, value.Length - copiedTo);
        return kept.ToString();
    }
}

/// <summary>
/// The text properties InputSanitizationPipelineBehavior cleans, cached per type.
/// Passwords, codes and keys are left alone: changing them (Trim, or removing "javascript:") would store a password different from the one the user typed,
/// while sign-in compares the raw text, so the user could never sign in.
/// </summary>
internal static class SanitizableProperties
{
    private static readonly string[] SensitiveNameParts = ["Password", "Code", "Token", "Secret", "Key"];
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, PropertyInfo[]> Cache = new();

    public static PropertyInfo[] For(Type type) => Cache.GetOrAdd(type, static t => t
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType == typeof(string) && p.CanRead && p.CanWrite)
        .Where(p => !SensitiveNameParts.Any(part => p.Name.Contains(part, StringComparison.OrdinalIgnoreCase)))
        .ToArray());
}

public sealed class ValidationPipelineBehavior<TMessage, TResponse>(IEnumerable<IValidator<TMessage>> validators)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        CancellationToken cancellationToken,
        MessageHandlerDelegate<TMessage, TResponse> next)
    {
        if (validators.Any())
        {
            var context = new ValidationContext<TMessage>(message);
            var validationResults = await Task.WhenAll(
                validators.Select(v => v.ValidateAsync(context, cancellationToken)));

            var failures = validationResults
                .SelectMany(r => r.Errors)
                .Where(f => f is not null)
                .ToList();

            if (failures.Count != 0)
            {
                throw new Madarik.Application.Common.Exceptions.ValidationException(failures);
            }
        }

        return await next(message, cancellationToken);
    }
}

/// <summary>
/// First link in the pipeline: a Span per command/query (shown under the HTTP request in the trace), request duration as a metric,
/// and a log warning for slow requests. Validation and business rule failures are recorded as a result, not as a system error.
/// </summary>
public sealed class TelemetryPipelineBehavior<TMessage, TResponse>(ILogger<TelemetryPipelineBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    private static readonly string RequestName = typeof(TMessage).Name;
    private static readonly string RequestKind = typeof(TMessage).Name.EndsWith("Query", StringComparison.Ordinal) ? "query" : "command";
    private static readonly TimeSpan SlowThreshold = TimeSpan.FromMilliseconds(500);

    public async ValueTask<TResponse> Handle(
        TMessage message,
        CancellationToken cancellationToken,
        MessageHandlerDelegate<TMessage, TResponse> next)
    {
        using var activity = Madarik.Application.Common.Diagnostics.MadarikDiagnostics.ActivitySource
            .StartActivity($"{RequestKind} {RequestName}", ActivityKind.Internal);
        activity?.SetTag("madarik.request.name", RequestName);
        activity?.SetTag("madarik.request.kind", RequestKind);

        var started = Stopwatch.GetTimestamp();
        var outcome = "success";
        try
        {
            return await next(message, cancellationToken);
        }
        catch (Madarik.Application.Common.Exceptions.ValidationException)
        {
            outcome = "invalid";
            throw;
        }
        catch (BusinessRuleException)
        {
            outcome = "rejected";
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        catch (Exception ex)
        {
            outcome = "error";
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            activity?.AddException(ex);
            throw;
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            activity?.SetTag("madarik.request.outcome", outcome);
            MadarikDiagnostics.RequestDuration.Record(
                elapsed.TotalSeconds,
                new KeyValuePair<string, object?>("madarik.request.name", RequestName),
                new KeyValuePair<string, object?>("madarik.request.kind", RequestKind),
                new KeyValuePair<string, object?>("madarik.request.outcome", outcome));

            if (elapsed > SlowThreshold)
            {
                logger.LogWarning("Slow Request Detected: {RequestName} took {ElapsedMilliseconds} ms",
                    RequestName, (long)elapsed.TotalMilliseconds);
            }
        }
    }
}
