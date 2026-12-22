using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// Waits while SolidWorks is busy. Without it, Windows gives up at once on a call that comes while SolidWorks draws,
    /// rebuilds, or shows a window. It needs a single-threaded (STA) thread.
    /// </summary>
    public sealed class BusyFilter : IDisposable
    {
        private const int WaitAtMostMs = 120000, TryAgainAfterMs = 250;
        private readonly IMessageFilter _before;

        public BusyFilter() { Marshal.ThrowExceptionForHR(CoRegisterMessageFilter(new Filter(), out _before)); }

        public void Dispose()
        {
            IMessageFilter ours;
            CoRegisterMessageFilter(_before, out ours);
        }

        /// <summary>Whether an error says that SolidWorks went away, so that no further call can work.</summary>
        public static bool IsGone(Exception ex)
        {
            COMException com = ex as COMException;
            if (com == null) return false;
            switch (unchecked((uint)com.ErrorCode))
            {
                case 0x800706BA: // RPC_S_SERVER_UNAVAILABLE
                case 0x800706BE: // RPC_S_CALL_FAILED
                case 0x800706BF: // RPC_S_CALL_FAILED_DNE
                case 0x80010007: // RPC_E_SERVER_DIED
                case 0x80010012: // RPC_E_SERVER_DIED_DNE
                case 0x80010108: // RPC_E_DISCONNECTED
                    return true;
                default: return false;
            }
        }

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IMessageFilter filter, out IMessageFilter before);

        [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMessageFilter
        {
            [PreserveSig] int HandleInComingCall(int callType, IntPtr caller, int ticks, IntPtr info);
            [PreserveSig] int RetryRejectedCall(IntPtr callee, int ticks, int rejectType);
            [PreserveSig] int MessagePending(IntPtr callee, int ticks, int pendingType);
        }

        private sealed class Filter : IMessageFilter
        {
            public int HandleInComingCall(int callType, IntPtr caller, int ticks, IntPtr info) { return 0; } // SERVERCALL_ISHANDLED
            /// <summary>Both "rejected" and "try again later" are tried again. -1 gives up.</summary>
            public int RetryRejectedCall(IntPtr callee, int ticks, int rejectType) { return ticks < WaitAtMostMs ? TryAgainAfterMs : -1; }
            public int MessagePending(IntPtr callee, int ticks, int pendingType) { return 2; } // PENDINGMSG_WAITDEFPROCESS
        }
    }

    /// <summary>
    /// A log of what is asked of SolidWorks, written to disk before it is asked. If SolidWorks stops, the last line says
    /// where. Without Open it writes nothing. Shown, when set, gets each step too.
    /// </summary>
    public static class CallLog
    {
        private static StreamWriter _file;

        public static void Open(string path) { _file = new StreamWriter(path, true); }

        public static Action<string> Shown;

        public static void Step(string what)
        {
            if (Shown != null) Shown(what);
            if (_file == null) return;
            _file.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + what);
            _file.Flush();
            ((FileStream)_file.BaseStream).Flush(true);
        }
    }
}
