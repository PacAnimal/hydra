using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.SignalR;
using Styx.Services;

namespace Styx.Filters;

[AttributeUsage(AttributeTargets.Method)]
public class AllowAnonymousHubAttribute : Attribute { }

public class AuthenticationHubFilter(IClientRegistry registry) : IHubFilter
{
    // read once per hub method, so bounded by the hubs' methods
    private readonly ConcurrentDictionary<MethodInfo, bool> _anonymous = new();

    // not async: a permitted call is handed straight on, with no state machine of its own
    public ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext context,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (_anonymous.GetOrAdd(context.HubMethod, static method => method.IsDefined(typeof(AllowAnonymousHubAttribute)))
            || registry.GetIdentity(context.Context.ConnectionId) != null)
            return next(context);

        // never run, so nothing else will let a pooled argument go
        foreach (var argument in context.HubMethodArguments) (argument as IDisposable)?.Dispose();
        context.Context.Abort();
        return ValueTask.FromException<object?>(new HubException("Not authenticated"));
    }
}
