# rust-web-transport

Rust-backed **WebTransport server transport** for [Decentraland Pulse](https://github.com/decentraland/pulse),
exposed to .NET via a C ABI. It lets the Pulse game server accept **browser** clients over
WebTransport (HTTP/3 over QUIC) alongside its existing ENet/UDP transport.

Built on [`web-transport-quinn`](https://docs.rs/web-transport-quinn) (QUIC via `quinn`). The
crate is a **generic byte pipe**: it does no framing or sequencing — Pulse channel semantics
(reliable-stream length framing, datagram sequencing/dedup) live in the C# layer. The native
library mirrors ENet's `enet_host_service` model so the .NET threading model is unchanged.

## Layout

```
crates/web_transport/      # the Rust cdylib
  src/host.rs              #   Host: quinn endpoint + accept loop + per-connection pumps
  src/cabi.rs              #   C ABI (wt_host_create / wt_host_service / wt_peer_send_* / ...)
  tests/                   #   lifecycle, session (connect/datagram/stream/disconnect), cabi
dotnet/                    # managed wrapper, packaged as Decentraland.RustWebTransport.nupkg
  WebTransportNative.cs    #   raw P/Invoke
  WebTransportHost.cs      #   idiomatic managed API (WebTransportHost)
.github/workflows/         # ci.yml (fmt/clippy/test + dotnet build), release.yml (per-RID nupkg)
```

## Build & test

```bash
cargo build -p web_transport          # build the cdylib + lib
cargo test  -p web_transport           # run the test suite (binds loopback, real client)
cargo clippy --all-targets -- -D warnings
dotnet build dotnet/DCL.WebTransport.csproj -c Release
```

The release `cdylib` and the NuGet package are produced by CI (`release.yml`) per RID
(win-x64, linux-x64, osx-x64, osx-arm64), not built locally.

## C ABI

The native entry points (see `crates/web_transport/src/cabi.rs`):

| Function | Purpose |
|---|---|
| `wt_host_create(WtConfig*) -> WtHost*` | bind the QUIC endpoint (cert/key PEM + `ip:port`) |
| `wt_host_destroy(WtHost*)` | shut down |
| `wt_host_service(WtHost*, timeout_ms, WtEvent*) -> i32` | poll/drain one event (ENet-style) |
| `wt_peer_send_stream(WtHost*, peer, ptr, len) -> i32` | write to the peer's reliable bidi stream |
| `wt_peer_send_datagram(WtHost*, peer, ptr, len) -> i32` | send an unreliable datagram |
| `wt_peer_disconnect(WtHost*, peer, reason) -> i32` | close a session |
| `wt_peer_rtt_us(WtHost*, peer, u64*) -> i32` | smoothed RTT (microseconds) |

`WtEvent.kind` is one of `Connect | Disconnect | StreamData | Datagram`. The event's
`data_ptr`/`data_len` are borrowed and valid only until the next `wt_host_service` call.

## .NET usage

```csharp
using var host = WebTransportHost.Create("0.0.0.0:4433", certPem, keyPem);
while (running)
{
    if (host.TryService(timeoutMs: 1, out WebTransportEvent ev))
    {
        switch (ev.Kind)
        {
            case WebTransportEventKind.Connect:    /* ev.PeerId, ev.RemoteAddress */ break;
            case WebTransportEventKind.Datagram:   /* ev.PeerId, ev.Data */          break;
            case WebTransportEventKind.StreamData: /* ev.PeerId, ev.Data */          break;
            case WebTransportEventKind.Disconnect: /* ev.PeerId, ev.Reason */        break;
        }
    }
    // host.SendDatagram(peerId, bytes); host.SendStream(peerId, bytes); host.Disconnect(peerId, 0);
}
```

### Client (test harness)

The crate also ships a **client** (`WebTransportClient`) so the .NET test client
(`DCLPulseTestClient`) can connect to a Pulse server over WebTransport:

```csharp
// serverCertHash: SHA-256 of the server's self-signed dev cert, or null for a CA-signed cert.
using var client = WebTransportClient.Connect("https://host:4433/", serverCertHash);
client.SendStream(handshakeBytes);          // the first reliable write also opens the bidi stream
while (running)
{
    if (client.TryService(timeoutMs: 1, out WebTransportEvent ev))
    {
        // ev.Kind: Datagram | StreamData | Disconnect   (PeerId is always 0 for a client)
    }
    // client.SendDatagram(input);  client.SendStream(reliableMsg);
}
```

## Releasing

Push a `v*` tag (or run the **Release** workflow with a version). CI builds the native libs for
all RIDs, packs `Decentraland.RustWebTransport.<version>.nupkg`, and attaches it to a GitHub
Release. Pulse fetches that nupkg via its `tools/fetch-rust-webtransport` script (see the Pulse
WebTransport integration plan).

## License

Apache-2.0.
