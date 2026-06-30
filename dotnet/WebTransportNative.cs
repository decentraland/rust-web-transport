using System;
using System.Runtime.InteropServices;

namespace DCL.WebTransport
{
    /// <summary>
    /// Raw P/Invoke bindings to the <c>web_transport</c> native library (the Rust cdylib).
    /// Mirrors the C ABI in <c>crates/web_transport/src/cabi.rs</c>: create → service → send →
    /// destroy, driven from a single dedicated thread.
    /// </summary>
    internal static class WebTransportNative
    {
        private const string LIBRARY_NAME = "web_transport";

        /// <summary>Mirror of the C <c>WtConfig</c>. String fields marshal to null-terminated UTF-8.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct WtConfig
        {
            [MarshalAs(UnmanagedType.LPUTF8Str)] public string BindAddr;
            [MarshalAs(UnmanagedType.LPUTF8Str)] public string CertPem;
            [MarshalAs(UnmanagedType.LPUTF8Str)] public string KeyPem;
        }

        /// <summary>
        /// Mirror of the C <c>WtEvent</c>. <see cref="DataPtr"/>/<see cref="DataLen"/> are borrowed
        /// from the host and only valid until the next <see cref="WtHostService"/> call — copy out
        /// immediately.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct WtEvent
        {
            public uint Kind;
            public uint Reason;
            public ulong PeerId;
            public IntPtr DataPtr;
            public UIntPtr DataLen;
        }

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_host_create")]
        internal static extern IntPtr WtHostCreate(in WtConfig config);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_host_destroy")]
        internal static extern void WtHostDestroy(IntPtr host);

        /// <returns>1 if an event was written to <paramref name="outEvent"/>, 0 on timeout.</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_host_service")]
        internal static extern int WtHostService(IntPtr host, uint timeoutMs, out WtEvent outEvent);

        /// <returns>1 if queued, 0 if the peer is gone.</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_peer_send_stream")]
        internal static extern unsafe int WtPeerSendStream(IntPtr host, ulong peerId, byte* data, nuint len);

        /// <returns>1 on success, 0 on failure (gone / too large).</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_peer_send_datagram")]
        internal static extern unsafe int WtPeerSendDatagram(IntPtr host, ulong peerId, byte* data, nuint len);

        /// <returns>1 on success, 0 if the peer is gone.</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_peer_disconnect")]
        internal static extern int WtPeerDisconnect(IntPtr host, ulong peerId, uint reason);

        /// <returns>1 and writes <paramref name="outRttUs"/> if connected, else 0.</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_peer_rtt_us")]
        internal static extern int WtPeerRttUs(IntPtr host, ulong peerId, out ulong outRttUs);

        // -------- Client --------

        /// <param name="certHash">SHA-256 of the server cert to trust, or null for system roots.</param>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_connect")]
        internal static extern unsafe IntPtr WtClientConnect([MarshalAs(UnmanagedType.LPUTF8Str)] string url, byte* certHash, nuint certHashLen);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_destroy")]
        internal static extern void WtClientDestroy(IntPtr client);

        /// <returns>1 if an event was written to <paramref name="outEvent"/>, 0 on timeout.</returns>
        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_service")]
        internal static extern int WtClientService(IntPtr client, uint timeoutMs, out WtEvent outEvent);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_send_stream")]
        internal static extern unsafe int WtClientSendStream(IntPtr client, byte* data, nuint len);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_send_datagram")]
        internal static extern unsafe int WtClientSendDatagram(IntPtr client, byte* data, nuint len);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_disconnect")]
        internal static extern int WtClientDisconnect(IntPtr client, uint reason);

        [DllImport(LIBRARY_NAME, CallingConvention = CallingConvention.Cdecl, EntryPoint = "wt_client_rtt_us")]
        internal static extern int WtClientRttUs(IntPtr client, out ulong outRttUs);
    }
}
