using System;
using System.Runtime.InteropServices;

namespace DCL.WebTransport
{
    /// <summary>
    /// Managed wrapper over the native WebTransport client. Connect with <see cref="Connect"/>,
    /// then drive it by calling <see cref="TryService"/> from a single dedicated thread. Used by
    /// the test client to exercise the Pulse WebTransport transport.
    ///
    /// Events surface as <see cref="WebTransportEvent"/>; a client has a single session, so
    /// <see cref="WebTransportEvent.PeerId"/> is always 0 and only
    /// <see cref="WebTransportEventKind.Datagram"/>, <see cref="WebTransportEventKind.StreamData"/>,
    /// and <see cref="WebTransportEventKind.Disconnect"/> occur.
    /// </summary>
    public sealed class WebTransportClient : IDisposable
    {
        private IntPtr handle;

        private WebTransportClient(IntPtr handle) => this.handle = handle;

        /// <summary>
        /// Connect to <paramref name="url"/> (e.g. <c>https://host:port/</c>). Blocks until the
        /// session is established.
        /// </summary>
        /// <param name="serverCertHash">
        /// SHA-256 of the server's certificate to trust (self-signed dev path), or null to validate
        /// against the system root store.
        /// </param>
        /// <exception cref="InvalidOperationException">If the connection fails.</exception>
        public static unsafe WebTransportClient Connect(string url, byte[]? serverCertHash = null)
        {
            IntPtr h;
            if (serverCertHash is { Length: > 0 })
            {
                fixed (byte* p = serverCertHash)
                    h = WebTransportNative.WtClientConnect(url, p, (nuint)serverCertHash.Length);
            }
            else
            {
                h = WebTransportNative.WtClientConnect(url, null, 0);
            }

            if (h == IntPtr.Zero)
                throw new InvalidOperationException($"web-transport: failed to connect to {url}");

            return new WebTransportClient(h);
        }

        /// <summary>Block up to <paramref name="timeoutMs"/> for the next event. False on timeout.</summary>
        public bool TryService(uint timeoutMs, out WebTransportEvent ev)
        {
            if (WebTransportNative.WtClientService(handle, timeoutMs, out WebTransportNative.WtEvent raw) == 0)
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

        /// <summary>Queue raw bytes for the reliable bidi stream. False if the session is gone.</summary>
        public unsafe bool SendStream(ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
                return WebTransportNative.WtClientSendStream(handle, p, (nuint)data.Length) != 0;
        }

        /// <summary>Send an unreliable datagram. False on failure (gone / too large).</summary>
        public unsafe bool SendDatagram(ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
                return WebTransportNative.WtClientSendDatagram(handle, p, (nuint)data.Length) != 0;
        }

        /// <summary>Close the session with an application error code.</summary>
        public bool Disconnect(uint reason = 0) =>
            WebTransportNative.WtClientDisconnect(handle, reason) != 0;

        /// <summary>Smoothed RTT to the server in microseconds.</summary>
        public bool TryGetRttMicros(out ulong rttMicros) =>
            WebTransportNative.WtClientRttUs(handle, out rttMicros) != 0;

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                WebTransportNative.WtClientDestroy(handle);
                handle = IntPtr.Zero;
            }
        }
    }
}
