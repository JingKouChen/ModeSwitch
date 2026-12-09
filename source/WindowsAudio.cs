using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace ModeSwitch
{
    internal enum AudioFlow { Playback, Recording }
    internal enum AudioRole { Console, Multimedia, Communications }

    internal sealed class AudioResult
    {
        internal readonly string Text;
        internal readonly bool Retry;
        internal readonly bool Applied;
        internal AudioResult(string text, bool retry = false, bool applied = false) { Text = text; Retry = retry; Applied = applied; }
    }

    internal sealed class WindowsAudio : IDisposable
    {
        private readonly IDeviceEnumerator enumerator = (IDeviceEnumerator)new DeviceEnumerator();

        internal List<DeviceChoice> Devices(AudioFlow flow)
        {
            IDeviceCollection collection;
            enumerator.EnumAudioEndpoints(flow, 1, out collection);
            var result = new List<DeviceChoice>();
            try
            {
                int count;
                collection.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IDevice device;
                    collection.Item(i, out device);
                    try
                    {
                        string id;
                        device.GetId(out id);
                        string name = ReadName(device);
                        result.Add(new DeviceChoice { Id = id, Name = name ?? id });
                    }
                    finally { Release(device); }
                }
            }
            finally { Release(collection); }
            return result.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        internal AudioResult Apply(AudioFlow flow, DeviceChoice target)
        {
            if (target == null || String.IsNullOrEmpty(target.Id)) return new AudioResult(L.T("保持不变", "Keep current"));
            try
            {
                if (!Devices(flow).Any(item => SameId(item.Id, target.Id)))
                    return new AudioResult(L.T("等待连接 · ", "Waiting for device · ") + target, true);

                var oldDefaults = new Dictionary<AudioRole, string>();
                foreach (AudioRole role in Enum.GetValues(typeof(AudioRole))) oldDefaults[role] = DefaultId(flow, role);
                var changes = new List<AudioRole>();
                IPolicyConfig policy = null;
                try
                {
                    foreach (var current in oldDefaults.Where(item => !SameId(item.Value, target.Id)))
                    {
                        if (policy == null) policy = (IPolicyConfig)new PolicyConfigClient();
                        Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(target.Id, current.Key));
                        changes.Add(current.Key);
                    }
                }
                catch (COMException)
                {
                    foreach (AudioRole role in changes)
                    {
                        string original = oldDefaults[role];
                        if (original != null && SameId(DefaultId(flow, role), target.Id))
                            policy.SetDefaultEndpoint(original, role);
                    }
                    throw;
                }
                finally { Release(policy); }

                bool applied = oldDefaults.Keys.All(role => SameId(DefaultId(flow, role), target.Id));
                return applied ? new AudioResult(target.ToString(), applied: true) : new AudioResult(L.T("等待 Windows 应用 · ", "Waiting for Windows to apply · ") + target, true);
            }
            catch (COMException ex) { return new AudioResult(L.T("切换失败 · ", "Switch failed · ") + target + " (0x" + ex.ErrorCode.ToString("X8") + ")", true); }
            catch (InvalidCastException) { return new AudioResult(L.T("此系统未提供默认音频切换接口", "The Windows default audio switching interface is unavailable")); }
        }

        internal string DescribeDefault(AudioFlow flow)
        {
            try
            {
                string primary = DefaultId(flow, AudioRole.Multimedia);
                string communications = DefaultId(flow, AudioRole.Communications);
                List<DeviceChoice> devices = Devices(flow);
                Func<string, string> name = id => id == null ? L.T("无默认设备", "No default device") :
                    (devices.FirstOrDefault(device => SameId(device.Id, id)) ?? new DeviceChoice { Name = L.T("设备名称不可用", "Device name unavailable") }).Name;
                return SameId(primary, communications) ? name(primary) : name(primary) + L.T("（通话：", " (communications: ") + name(communications) + "）";
            }
            catch (COMException) { return L.T("当前设备未能读取", "Could not read the current device"); }
        }

        internal string DefaultId(AudioFlow flow, AudioRole role)
        {
            IDevice device;
            int code = enumerator.GetDefaultAudioEndpoint(flow, role, out device);
            if (code == unchecked((int)0x80070490)) return null;
            Marshal.ThrowExceptionForHR(code);
            try
            {
                string id;
                device.GetId(out id);
                return id;
            }
            finally { Release(device); }
        }

        private static bool SameId(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static string ReadName(IDevice device)
        {
            IPropertyStore store;
            device.OpenPropertyStore(0, out store);
            var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            var value = new PropVariant();
            try
            {
                store.GetValue(ref key, out value);
                return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
            }
            finally
            {
                PropVariantClear(ref value);
                Release(store);
            }
        }

        public void Dispose() { Release(enumerator); }
        private static void Release(object item) { if (item != null) Marshal.ReleaseComObject(item); }

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { internal Guid Format; internal uint Id; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr Pointer;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(AudioFlow flow, uint mask, out IDeviceCollection collection);
            [PreserveSig] int GetDefaultAudioEndpoint(AudioFlow flow, AudioRole role, out IDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceCollection
        {
            void GetCount(out int count);
            void Item(int index, out IDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
            void OpenPropertyStore(uint access, out IPropertyStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint position, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClient { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            // Unused slots preserve the Windows IPolicyConfig vtable layout before SetDefaultEndpoint.
            void GetMixFormat();
            void GetDeviceFormat();
            void ResetDeviceFormat();
            void SetDeviceFormat();
            void GetProcessingPeriod();
            void SetProcessingPeriod();
            void GetShareMode();
            void SetShareMode();
            void GetPropertyValue();
            void SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, AudioRole role);
        }
    }
}
