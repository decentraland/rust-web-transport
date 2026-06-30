using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DCL.WebTransport
{
    /// <summary>Event kinds drained from a <see cref="WebTransportHost"/>.</summary>
    public enum WebTransportEventKind
    {
        None = 0,
        Connect = 1,
        Disconnect = 2,
        StreamData = 3,
        Datagram = 4,
    }

    /// <summary>
    /// A single event drained from the host. <see cref="Data"/> has already been copied out of the
    /// native buffer, so it remains valid after the next service call.
    /// </summary>
    public readonly struct WebTransportEvent
    {
        public WebTransportEventKind Kind { get; }
        public ulong PeerId { get; }

        /// <summary>For <see cref="WebTransportEventKind.Disconnect"/>, the close code; otherwise 0.</summary>
        public uint Reason { get; }

        /// <summary>
        /// Raw payload: the peer's address (UTF-8) for <see cref="WebTransportEventKind.Connect"/>,
        /// the stream/datagram bytes for data events, empty otherwise.
        /// </summary>
        public byte[] Data { get; }

        public WebTransportEvent(WebTransportEventKind kind, ulong peerId, uint reason, byte[] data)
        {
            Kind = kind;
            PeerId = peerId;
            Reason = reason;
            Data = data;
        }

        /// <summary>The remote <c>ip:port</c>, valid for <see cref="WebTransportEventKind.Connect"/>.</summary>
        public string RemoteAddress => Encoding.UTF8.GetString(Data);
    }

    /// <summary>
    /// Managed wrapper over the native WebTransport host. Construct with <see cref="Create"/>, then
    /// drive it by calling <see cref="TryService"/> from a single dedicated thread (the ENet model).
    /// The other methods may be called from that same thread between service calls.
    /// </summary>
    public sealed class WebTransportHost : IDisposable
    {
        private IntPtr handle;

        private WebTransportHost(IntPtr handle) => this.handle = handle;

        /// <summary>Bind the QUIC endpoint and start accepting WebTransport sessions.</summary>
        /// <exception cref="InvalidOperationException">If the config, bind address, or cert is invalid.</exception>
        public static WebTransportHost Create(string bindAddr, string certPem, string keyPem)
        {
            var config = new WebTransportNative.WtConfig
            {
                BindAddr = bindAddr,
                CertPem = certPem,
                KeyPem = keyPem,
            };

            IntPtr h = WebTransportNative.WtHostCreate(in config);
            if (h == IntPtr.Zero)
                throw new InvalidOperationException("web-transport: failed to create host (bad config, bind address, or certificate)");

            return new WebTransportHost(h);
        }

        /// <summary>
        /// Block up to <paramref name="timeoutMs"/> for the next event. Returns false on timeout.
        /// </summary>
        public bool TryService(uint timeoutMs, out WebTransportEvent ev)
        {
            if (WebTransportNative.WtHostService(handle, timeoutMs, out WebTransportNative.WtEvent raw) == 0)
            {
                ev = default;
                return false;
            }

            int len = checked((int)raw.DataLen);
            byte[] data;
            if (raw.DataPtr != IntPtr.Zero && len > 0)
            {
                data = new byte[len];
                Marshal.Copy(raw.DataPtr, data, 0, len);
            }
            else
            {
                data = Array.Empty<byte>();
            }

            ev = new WebTransportEvent((WebTransportEventKind)raw.Kind, raw.PeerId, raw.Reason, data);
            return true;
        }

        /// <summary>Queue raw bytes for the peer's reliable bidi stream. False if the peer is gone.</summary>
        public unsafe bool SendStream(ulong peerId, ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
                return WebTransportNative.WtPeerSendStream(handle, peerId, p, (nuint)data.Length) != 0;
        }

        /// <summary>Send an unreliable datagram to the peer. False on failure (gone / too large).</summary>
        public unsafe bool SendDatagram(ulong peerId, ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
                return WebTransportNative.WtPeerSendDatagram(handle, peerId, p, (nuint)data.Length) != 0;
        }

        /// <summary>Close the peer's session with an application error code. False if gone.</summary>
        public bool Disconnect(ulong peerId, uint reason) =>
            WebTransportNative.WtPeerDisconnect(handle, peerId, reason) != 0;

        /// <summary>Smoothed RTT to the peer in microseconds, if still connected.</summary>
        public bool TryGetRttMicros(ulong peerId, out ulong rttMicros) =>
            WebTransportNative.WtPeerRttUs(handle, peerId, out rttMicros) != 0;

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                WebTransportNative.WtHostDestroy(handle);
                handle = IntPtr.Zero;
            }
        }
    }
}
