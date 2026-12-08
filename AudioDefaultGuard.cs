using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Windows.Forms;

namespace WindowsAudioDefaultLock
{
    public sealed class AudioDefaultGuard : IDisposable
    {
        private const uint Active = 1;
        private const int NotFound = unchecked((int)0x80070490);
        private readonly IMmDeviceEnumerator devices;
        private readonly IPolicyConfig policy;
        private readonly WindowsFormsSynchronizationContext ui;
        private readonly Notifications notifications;
        private readonly System.Windows.Forms.Timer settle;
        private HashSet<string> active;
        private string[,] defaults;
        private readonly Dictionary<string, DateTime> recent = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private bool registered;
        private volatile bool disposed;
        private readonly string[] lockedDevices = new string[2];
        public bool ProtectNewDevices { get; set; }
        public event EventHandler<ErrorEventArgs> Failed;

        public AudioDefaultGuard()
        {
            devices = (IMmDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            settle = new System.Windows.Forms.Timer { Interval = 350 };
            try
            {
                policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")));
                ui = new WindowsFormsSynchronizationContext();
                notifications = new Notifications(this);
                settle.Tick += Reconcile;
                Check(devices.RegisterEndpointNotificationCallback(notifications));
                registered = true;
                active = ReadActive();
                defaults = ReadDefaults();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string GetCurrentDefault(int flow)
        {
            return ReadDefault(flow, 0);
        }

        public void SetLockedDevice(int flow, string id)
        {
            lockedDevices[flow] = String.IsNullOrEmpty(id) ? null : id;
            if (!settle.Enabled) settle.Start();
        }

        private void QueueRefresh()
        {
            if (disposed) return;
            try { ui.Post(delegate
            {
                if (disposed) return;
                // Start on the first notification to bound the delay during a burst.
                if (!settle.Enabled) settle.Start();
            }, null); }
            catch (InvalidAsynchronousStateException) { }
            catch (InvalidOperationException) { }
        }

        private void Reconcile(object sender, EventArgs args)
        {
            settle.Stop();
            try
            {
                HashSet<string> nowActive = ReadActive();
                DateTime now = DateTime.UtcNow;
                foreach (string id in new List<string>(recent.Keys))
                    if (recent[id] <= now || !nowActive.Contains(id)) recent.Remove(id);
                foreach (string id in nowActive)
                    if (!active.Contains(id)) recent[id] = now.AddSeconds(2);

                active = nowActive;
                for (int flow = 0; flow < 2; flow++)
                {
                    for (int role = 0; role < 3; role++)
                    {
                        string selected = ReadDefault(flow, role);
                        string previous = defaults[flow, role];
                        string locked = lockedDevices[flow];
                        string desired = GetDesiredDefault(locked, previous, selected, nowActive, recent, ProtectNewDevices);
                        if (desired == null) continue;

                        try
                        {
                            Check(policy.SetDefaultEndpoint(desired, role));
                            if (!String.Equals(ReadDefault(flow, role), desired, StringComparison.OrdinalIgnoreCase))
                                Report(new COMException("Windows did not confirm the requested audio default."));
                        }
                        catch (COMException exception)
                        {
                            Report(exception);
                        }
                    }
                }
                defaults = ReadDefaults();
            }
            catch (COMException exception)
            {
                Report(exception);
            }
        }

        internal static string GetDesiredDefault(string locked, string previous, string selected,
            HashSet<string> nowActive, Dictionary<string, DateTime> recent, bool protectNewDevices)
        {
            if (locked != null)
                return nowActive.Contains(locked) && !String.Equals(locked, selected, StringComparison.OrdinalIgnoreCase)
                    ? locked : null;

            return protectNewDevices && ShouldRestore(previous, selected, nowActive, recent) ? previous : null;
        }

        internal static bool ShouldRestore(string previous, string selected, HashSet<string> nowActive,
            Dictionary<string, DateTime> recent)
        {
            return previous != null && selected != null
                && !String.Equals(previous, selected, StringComparison.OrdinalIgnoreCase)
                && nowActive.Contains(previous) && recent.ContainsKey(selected);
        }

        private void Report(COMException exception)
        {
            EventHandler<ErrorEventArgs> handler = Failed;
            if (handler != null) handler(this, new ErrorEventArgs(exception.Message));
        }

        private HashSet<string> ReadActive()
        {
            IMmDeviceCollection collection;
            Check(devices.EnumAudioEndpoints(2, Active, out collection));
            try
            {
                uint count;
                Check(collection.GetCount(out count));
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (uint index = 0; index < count; index++)
                {
                    IMmDevice endpoint;
                    Check(collection.Item(index, out endpoint));
                    try { ids.Add(ReadId(endpoint)); }
                    finally { Marshal.ReleaseComObject(endpoint); }
                }
                return ids;
            }
            finally { Marshal.ReleaseComObject(collection); }
        }

        private string[,] ReadDefaults()
        {
            var result = new string[2, 3];
            for (int flow = 0; flow < 2; flow++)
                for (int role = 0; role < 3; role++)
                    result[flow, role] = ReadDefault(flow, role);
            return result;
        }

        private string ReadDefault(int flow, int role)
        {
            IMmDevice endpoint;
            int status = devices.GetDefaultAudioEndpoint(flow, role, out endpoint);
            if (status == NotFound) return null;
            Check(status);
            try { return ReadId(endpoint); }
            finally { Marshal.ReleaseComObject(endpoint); }
        }

        private static string ReadId(IMmDevice endpoint)
        {
            string id;
            Check(endpoint.GetId(out id));
            return id;
        }

        private static void Check(int status) { Marshal.ThrowExceptionForHR(status); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (registered) devices.UnregisterEndpointNotificationCallback(notifications);
            settle.Dispose();
            if (ui != null) ui.Dispose();
            if (policy != null) Marshal.ReleaseComObject(policy);
            Marshal.ReleaseComObject(devices);
        }

        public sealed class ErrorEventArgs : EventArgs
        {
            public ErrorEventArgs(string message) { Message = message; }
            public string Message { get; private set; }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class Notifications : IMMNotificationClient
        {
            private readonly AudioDefaultGuard owner;
            public Notifications(AudioDefaultGuard owner) { this.owner = owner; }
            public int OnDeviceStateChanged(string id, uint state) { owner.QueueRefresh(); return 0; }
            public int OnDeviceAdded(string id) { owner.QueueRefresh(); return 0; }
            public int OnDeviceRemoved(string id) { owner.QueueRefresh(); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { owner.QueueRefresh(); return 0; }
            public int OnPropertyValueChanged(string id, PropertyKey key) { return 0; }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey { public Guid FormatId; public uint PropertyId; }

    [ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMmDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint stateMask, out IMmDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMmDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMmDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient callback);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMmDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMmDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMmDevice
    {
        void Activate();
        void OpenPropertyStore();
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        // Unused methods reserve the preceding vtable slots.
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
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
