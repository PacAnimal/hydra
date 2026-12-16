using Common.DTO;

namespace Common.Interfaces;

/// <summary>
/// The relay's methods. Send's payload is a type parameter so the relay can bind it pooled where a client sends a
/// byte[]; both encode the same on the wire.
/// </summary>
public interface IStyxServer<in TPayload>
{
    // nullable because a peer can send nil where the login should be; the relay refuses it like any other
    // incomplete login rather than faulting the invocation
    Task<RelayLoginResponse> Authenticate(RelayLogin? login);
    Task<bool> Ping();
    Task<string> GetMyIp();
    Task Send(string[] targetHosts, TPayload payload);
}

public interface IStyxServer : IStyxServer<byte[]>;
