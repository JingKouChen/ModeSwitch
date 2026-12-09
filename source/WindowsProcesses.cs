using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

namespace ModeSwitch
{
    internal sealed class WindowsProcesses
    {
        private const uint SnapshotProcesses = 2;
        private static readonly uint OwnId = GetCurrentProcessId();
        private uint foreground;

        internal ProgramRule Match(Configuration configuration, out ISet<string> running)
        {
            running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint activeId;
            GetWindowThreadProcessId(ActiveWindow(), out activeId);
            // Keep the preceding window while the switcher's own settings or confirmation has focus.
            if (activeId != OwnId && activeId != 0) foreground = activeId;
            if (!configuration.AutoSwitch || !configuration.Rules.Any(r => r.Enabled)) return null;

            var names = Snapshot();
            string active;
            names.TryGetValue(foreground, out active);
            var executableNames = new HashSet<string>(names.Values, StringComparer.OrdinalIgnoreCase);
            running = executableNames;
            return configuration.Rules.FirstOrDefault(rule => rule.Enabled &&
                (rule.Trigger == Trigger.Foreground ? String.Equals(rule.Executable, active, StringComparison.OrdinalIgnoreCase) :
                    executableNames.Contains(rule.Executable)));
        }

        internal static IntPtr ActiveWindow() { return GetForegroundWindow(); }

        internal static string[] RunningNames()
        {
            return Snapshot().Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal static Dictionary<uint, string> Snapshot()
        {
            var result = new Dictionary<uint, string>();
            uint ownSession;
            if (!ProcessIdToSessionId(OwnId, out ownSession)) throw new Win32Exception();
            using (SafeFileHandle snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0))
            {
                if (snapshot.IsInvalid) throw new Win32Exception();
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                if (!Process32First(snapshot, ref entry)) throw new Win32Exception();
                do
                {
                    uint session;
                    if (entry.Id != OwnId && ProcessIdToSessionId(entry.Id, out session) && session == ownSession)
                        result[entry.Id] = entry.Executable;
                }
                while (Process32Next(snapshot, ref entry));
            }
            return result;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry
        {
            internal uint Size, Usage, Id;
            internal UIntPtr DefaultHeap;
            internal uint Module, Threads, ParentId;
            internal int Priority;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Executable;
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint id);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ProcessIdToSessionId(uint id, out uint session);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    }
}
