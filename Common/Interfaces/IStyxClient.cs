using Cathedral.Utils;

namespace Common.Interfaces;

/// <summary>
/// The relay's calls to a client. Receive's payload is a type parameter so a client can bind it pooled where the relay
/// writes a byte[]; both encode the same on the wire.
/// </summary>
public interface IStyxClient<in TPayload>
{
    Task Receive(string sourceHost, string sourceIp, TPayload payload);
    Task Kicked(string reason);
    // sent on every connect/disconnect in the network; lists peers currently online, excluding the recipient
    Task Peers(string[] hostNames);
}

public interface IStyxClient : IStyxClient<byte[]>;

// binds Receive's payload into pooled segments, which the receiver disposes; nil binds as null
public interface IPooledStyxClient : IStyxClient<SegmentedBuffer?>;
