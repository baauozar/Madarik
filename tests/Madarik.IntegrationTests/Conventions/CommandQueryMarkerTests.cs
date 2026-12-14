using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Every message in Application is either a command (<see cref="ICommand{TResponse}"/>) that changes state, or a query
/// (<see cref="IQuery{TResponse}"/>) that only reads; there are no plain IRequest messages, and the name matches the type.
/// </summary>
public sealed class CommandQueryMarkerTests
{
    private static readonly Type[] Messages = typeof(IAppDbContext).Assembly.GetTypes()
        .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IMessage).IsAssignableFrom(t))
        .ToArray();

    private static bool Implements(Type type, Type openGeneric, Type? plain = null)
        => (plain?.IsAssignableFrom(type) ?? false) ||
           type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == openGeneric);

    private static bool IsCommand(Type t) => Implements(t, typeof(ICommand<>), typeof(ICommand));
    private static bool IsQuery(Type t) => Implements(t, typeof(IQuery<>));

    [Fact]
    public void EveryMessage_IsACommandOrAQuery_NotAPlainRequest()
    {
        Assert.NotEmpty(Messages);
        var plain = Messages.Where(t => !IsCommand(t) && !IsQuery(t)).Select(t => t.Name).Order().ToList();
        Assert.True(plain.Count == 0, "Plain IRequest: " + string.Join(", ", plain));
    }

    [Fact]
    public void CommandsEndInCommand_AndQueriesEndInQuery()
    {
        var misnamed = Messages
            .Where(t => (IsCommand(t) && !t.Name.EndsWith("Command", StringComparison.Ordinal)) ||
                        (IsQuery(t) && !t.Name.EndsWith("Query", StringComparison.Ordinal)))
            .Select(t => t.Name).Order().ToList();
        Assert.True(misnamed.Count == 0, "Misnamed: " + string.Join(", ", misnamed));
    }

    [Fact]
    public void AQuery_NeverClearsThePublicCache()
    {
        var offenders = Messages.Where(t => IsQuery(t) && typeof(IInvalidatesPublicCache).IsAssignableFrom(t))
            .Select(t => t.Name).ToList();
        Assert.Empty(offenders);
    }
}
