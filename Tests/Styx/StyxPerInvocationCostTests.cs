using System.Reflection;
using Cathedral.Utils;
using Common.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Styx;
using Styx.Filters;
using Styx.Services;
using Tests.Setup;

namespace Tests.Styx;

/// <summary>
/// What the relay's heap pays per invocation outside the payload, on one thread and one call at a time: the
/// authentication filter every hub call passes, and handing one relayed message to its target's writer.
/// </summary>
[TestFixture]
public class StyxPerInvocationCostTests
{
    private const int Calls = 64;
    private const int Warmup = 8;
    // the argument array a Receive is written with, and the write's state machine in an unoptimised build, which makes
    // it a class; the order kept across several targets costs two arrays and a WhenAll on top
    private const int ReceiveBudget = 128;
    private static readonly string[] OneTarget = ["peer"];

    private static readonly MethodInfo Anonymous = typeof(StyxHub).GetMethod(nameof(StyxHub.Ping))!;
    private static readonly MethodInfo Authenticated = typeof(StyxHub).GetMethod(nameof(StyxHub.GetMyIp))!;
    // boxed once, so the measurement is the filter's and not this result's
    private static readonly object Yes = true;
    private static readonly Func<HubInvocationContext, ValueTask<object?>> Ran = static _ => ValueTask.FromResult<object?>(Yes);

    [Test]
    public async Task AnAnonymousMethodRunsWithoutALogin()
    {
        var (filter, _) = Filter();
        var caller = new FakeCaller("stranger");

        var result = await filter.InvokeMethodAsync(Invocation(caller, Anonymous, []), Ran);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(caller.Aborted, Is.False);
        }
    }

    [Test]
    public async Task AnyOtherMethodIsRefusedWithoutALogin_AndItsArgumentsLetGo()
    {
        var (filter, _) = Filter();
        var caller = new FakeCaller("stranger");
        var payload = SegmentedBuffer.From([1, 2, 3]);
        var ran = false;

        // asked twice, so a cached answer is what refuses the second
        for (var i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync<HubException>(async () => await filter.InvokeMethodAsync(Invocation(caller, Authenticated, [OneTarget, payload]), _ =>
            {
                ran = true;
                return ValueTask.FromResult<object?>(null);
            }));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ran, Is.False);
            Assert.That(caller.Aborted, Is.True);
            Assert.That(payload.Length, Is.Zero, "a refused call's pooled payload must be let go");
        }
    }

    [Test]
    public async Task AnyOtherMethodRunsOnceLoggedIn()
    {
        var (filter, registry) = Filter();
        registry.Register("member", Guid.NewGuid(), "host", "10.0.0.1", "10.0.0.2");
        var caller = new FakeCaller("member");

        var result = await filter.InvokeMethodAsync(Invocation(caller, Authenticated, []), Ran);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(caller.Aborted, Is.False);
        }
    }

    // whether a method is anonymous is read once per method, never per call
    [TestCase(true)]
    [TestCase(false)]
    public void TheFilterAllocatesNothingPerCall(bool anonymous)
    {
        var (filter, registry) = Filter();
        registry.Register("member", Guid.NewGuid(), "host", "10.0.0.1", "10.0.0.2");
        var invocation = Invocation(new FakeCaller("member"), anonymous ? Anonymous : Authenticated, []);

        var perCall = PerCall((filter, invocation), static state =>
        {
            var pending = state.filter.InvokeMethodAsync(state.invocation, Ran);
            if (!pending.IsCompletedSuccessfully) throw new InvalidOperationException("the filter did not pass the call straight through");
        });

        TestContext.Out.WriteLine($"the filter allocated {perCall} per call");
        Assert.That(perCall, Is.Zero);
    }

    // one target, the usual case, costs its argument array and no bookkeeping for an order across targets
    [Test]
    public void HandingOneMessageToOneTargetCostsOnlyItsArguments()
    {
        var writer = new PeerWriter(new TakingLifetimeManager(), TimeProvider.System, NullLogger<PeerWriter>.Instance);
        writer.Track(new FakeCaller("peer"));
        var payload = SegmentedBuffer.From([1, 2, 3]);
        try
        {
            var perCall = PerCall((writer, payload), static state =>
            {
                if (!state.writer.Receive(OneTarget, "sender", "127.0.0.1", state.payload).IsCompletedSuccessfully)
                    throw new InvalidOperationException("the target did not take the message at once");
            });

            TestContext.Out.WriteLine($"handing one message to one target allocated {perCall} per call");
            Assert.That(perCall, Is.LessThanOrEqualTo(ReceiveBudget));
        }
        finally
        {
            writer.Forget("peer");
            payload.Dispose();
        }
    }

    // the bytes this thread allocates per call, past the warmup
    private static long PerCall<TState>(TState state, Action<TState> call)
    {
        for (var i = 0; i < Warmup; i++) call(state);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) call(state);
        return (GC.GetAllocatedBytesForCurrentThread() - before) / Calls;
    }

    private static (AuthenticationHubFilter Filter, ClientRegistry Registry) Filter()
    {
        var registry = new ClientRegistry(NullLogger<ClientRegistry>.Instance);
        return (new AuthenticationHubFilter(registry), registry);
    }

    private static HubInvocationContext Invocation(HubCallerContext caller, MethodInfo method, object?[] arguments) =>
        new(caller, new ServiceCollection().BuildServiceProvider(), new Probe(), method, arguments);

    private sealed class Probe : Hub;

    // a target that takes every message at once
    private sealed class TakingLifetimeManager()
        : SharedHubLifetimeManager<StyxHub>(new DefaultHubLifetimeManager<StyxHub>(NullLogger<DefaultHubLifetimeManager<StyxHub>>.Instance))
    {
        public override Task SendConnectionAsync(string connectionId, string methodName, object?[] args, CancellationToken cancellationToken = default) =>
            methodName == nameof(IStyxClient.Receive) ? Task.CompletedTask : throw new InvalidOperationException($"the writer sent {methodName}");
    }
}
