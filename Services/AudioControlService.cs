using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Pebble.Services
{
    public class AudioStatus
    {
        public bool Available { get; set; }
        public double VolumePercent { get; set; }
        public bool IsMuted { get; set; }
        public string ActiveDeviceName { get; set; }
    }

    public class AudioOutputDeviceItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsDefault { get; set; }
    }

    public class AudioControlService : IDisposable
    {
        private static readonly Guid ClsidDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid ClsidPolicyConfig = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
        private static readonly Guid IidAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid PkeyDeviceFriendlyNameFmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
        private const uint PkeyDeviceFriendlyNamePid = 14;

        private IMMDeviceEnumerator _notifyEnumerator;
        private EndpointNotificationClient _notifyClient;
        private bool _devicesDirty = true;
        private List<AudioOutputDeviceItem> _cachedDevices = new List<AudioOutputDeviceItem>();
        private string _cachedDefaultDeviceName = string.Empty;

        public event Action DevicesChanged;

        public AudioControlService()
        {
            TryRegisterNotifications();
        }

        private void TryRegisterNotifications()
        {
            try
            {
                Type enumType = Type.GetTypeFromCLSID(ClsidDeviceEnumerator);
                if (enumType == null) return;
                _notifyEnumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);
                if (_notifyEnumerator == null) return;
                _notifyClient = new EndpointNotificationClient(this);
                _notifyEnumerator.RegisterEndpointNotificationCallback(_notifyClient);
            }
            catch
            {
            }
        }

        internal void OnEndpointNotify()
        {
            _devicesDirty = true;
            if (DevicesChanged != null)
            {
                try { DevicesChanged(); } catch { }
            }
        }

        public AudioStatus GetStatus()
        {
            IAudioEndpointVolume ep = null;
            try
            {
                ep = GetEndpointVolume();
                if (ep == null)
                {
                    return new AudioStatus { Available = false };
                }

                float scalar;
                bool muted;
                Marshal.ThrowExceptionForHR(ep.GetMasterVolumeLevelScalar(out scalar));
                Marshal.ThrowExceptionForHR(ep.GetMute(out muted));

                if (_devicesDirty || string.IsNullOrEmpty(_cachedDefaultDeviceName))
                {
                    GetOutputDevices(false);
                }

                return new AudioStatus
                {
                    Available = true,
                    VolumePercent = Math.Max(0.0, Math.Min(100.0, scalar * 100.0)),
                    IsMuted = muted,
                    ActiveDeviceName = _cachedDefaultDeviceName
                };
            }
            catch
            {
                return new AudioStatus { Available = false };
            }
            finally
            {
                if (ep != null)
                {
                    try { Marshal.ReleaseComObject(ep); } catch { }
                }
            }
        }

        public List<AudioOutputDeviceItem> GetOutputDevices(bool forceRefresh)
        {
            if (!forceRefresh && !_devicesDirty && _cachedDevices.Count > 0)
            {
                return new List<AudioOutputDeviceItem>(_cachedDevices);
            }

            List<AudioOutputDeviceItem> list = new List<AudioOutputDeviceItem>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            IMMDevice defaultDev = null;

            try
            {
                Type enumType = Type.GetTypeFromCLSID(ClsidDeviceEnumerator);
                if (enumType == null) return list;
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);
                if (enumerator == null) return list;

                string defaultId = string.Empty;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out defaultDev) == 0 && defaultDev != null)
                {
                    try { defaultDev.GetId(out defaultId); } catch { }
                }

                // eRender = 0, DEVICE_STATE_ACTIVE = 1
                int hr = enumerator.EnumAudioEndpoints(0, 1, out collection);
                if (hr != 0 || collection == null) return list;

                uint count;
                collection.GetCount(out count);
                string defaultFriendly = string.Empty;

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (collection.Item(i, out dev) != 0 || dev == null) continue;
                        string id;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;

                        string name = ReadDeviceFriendlyName(dev);
                        if (string.IsNullOrEmpty(name))
                        {
                            name = "Output " + (i + 1);
                        }

                        bool isDef = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        if (isDef)
                        {
                            defaultFriendly = name;
                        }

                        list.Add(new AudioOutputDeviceItem
                        {
                            Id = id,
                            Name = name,
                            IsDefault = isDef
                        });
                    }
                    catch
                    {
                    }
                    finally
                    {
                        if (dev != null)
                        {
                            try { Marshal.ReleaseComObject(dev); } catch { }
                        }
                    }
                }

                _cachedDevices = list;
                _cachedDefaultDeviceName = defaultFriendly;
                _devicesDirty = false;
            }
            catch
            {
            }
            finally
            {
                if (defaultDev != null) { try { Marshal.ReleaseComObject(defaultDev); } catch { } }
                if (collection != null) { try { Marshal.ReleaseComObject(collection); } catch { } }
                if (enumerator != null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
            }

            return new List<AudioOutputDeviceItem>(list);
        }

        public bool SetDefaultOutputDevice(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return false;
            }

            object rawPolicy = null;
            try
            {
                Type policyType = Type.GetTypeFromCLSID(ClsidPolicyConfig);
                if (policyType == null) return false;
                rawPolicy = Activator.CreateInstance(policyType);
                if (rawPolicy == null) return false;

                IPolicyConfig p10 = rawPolicy as IPolicyConfig;
                if (p10 != null)
                {
                    int hr0 = p10.SetDefaultEndpoint(deviceId, 0); // eConsole
                    int hr1 = p10.SetDefaultEndpoint(deviceId, 1); // eMultimedia
                    int hr2 = p10.SetDefaultEndpoint(deviceId, 2); // eCommunications
                    if (hr0 == 0 || hr1 == 0 || hr2 == 0)
                    {
                        _devicesDirty = true;
                        return true;
                    }
                }

                IPolicyConfigVista pVista = rawPolicy as IPolicyConfigVista;
                if (pVista != null)
                {
                    int hr0 = pVista.SetDefaultEndpoint(deviceId, 0);
                    int hr1 = pVista.SetDefaultEndpoint(deviceId, 1);
                    int hr2 = pVista.SetDefaultEndpoint(deviceId, 2);
                    if (hr0 == 0 || hr1 == 0 || hr2 == 0)
                    {
                        _devicesDirty = true;
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                if (rawPolicy != null)
                {
                    try { Marshal.ReleaseComObject(rawPolicy); } catch { }
                }
            }
            return false;
        }

        public bool SetMasterVolumePercent(double percent)
        {
            IAudioEndpointVolume ep = null;
            try
            {
                ep = GetEndpointVolume();
                if (ep == null) return false;

                float clamped = (float)Math.Max(0.0, Math.Min(1.0, percent / 100.0));
                Guid ctx = Guid.Empty;
                Marshal.ThrowExceptionForHR(ep.SetMasterVolumeLevelScalar(clamped, ref ctx));
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (ep != null)
                {
                    try { Marshal.ReleaseComObject(ep); } catch { }
                }
            }
        }

        public bool ToggleMute(out bool nextMutedState)
        {
            nextMutedState = false;
            IAudioEndpointVolume ep = null;
            try
            {
                ep = GetEndpointVolume();
                if (ep == null) return false;

                bool current;
                Marshal.ThrowExceptionForHR(ep.GetMute(out current));
                nextMutedState = !current;
                Guid ctx = Guid.Empty;
                Marshal.ThrowExceptionForHR(ep.SetMute(nextMutedState, ref ctx));
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (ep != null)
                {
                    try { Marshal.ReleaseComObject(ep); } catch { }
                }
            }
        }

        private static string ReadDeviceFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            PROPVARIANT pv = new PROPVARIANT();
            try
            {
                if (dev.OpenPropertyStore(0 /* STGM_READ */, out store) != 0 || store == null)
                {
                    return string.Empty;
                }
                PROPERTYKEY key = new PROPERTYKEY
                {
                    fmtid = PkeyDeviceFriendlyNameFmtId,
                    pid = PkeyDeviceFriendlyNamePid
                };
                if (store.GetValue(ref key, out pv) == 0 && pv.vt == 31 && pv.val1 != IntPtr.Zero)
                {
                    string s = Marshal.PtrToStringUni(pv.val1);
                    return s != null ? s.Trim() : string.Empty;
                }
            }
            catch
            {
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
                if (store != null) { try { Marshal.ReleaseComObject(store); } catch { } }
            }
            return string.Empty;
        }

        private static IAudioEndpointVolume GetEndpointVolume()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                Type enumType = Type.GetTypeFromCLSID(ClsidDeviceEnumerator);
                if (enumType == null) return null;
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);
                if (enumerator == null) return null;

                // eRender = 0, eMultimedia = 1
                int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out device);
                if (hr != 0 || device == null) return null;

                Guid iid = IidAudioEndpointVolume;
                object obj;
                hr = device.Activate(iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out obj);
                if (hr != 0) return null;

                return obj as IAudioEndpointVolume;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (device != null) { try { Marshal.ReleaseComObject(device); } catch { } }
                if (enumerator != null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
            }
        }

        public void Dispose()
        {
            if (_notifyEnumerator != null)
            {
                if (_notifyClient != null)
                {
                    try { _notifyEnumerator.UnregisterEndpointNotificationCallback(_notifyClient); } catch { }
                    _notifyClient = null;
                }
                try { Marshal.ReleaseComObject(_notifyEnumerator); } catch { }
                _notifyEnumerator = null;
            }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr val1;
            public IntPtr val2;
        }

        private sealed class EndpointNotificationClient : IMMNotificationClient
        {
            private readonly AudioControlService _owner;
            public EndpointNotificationClient(AudioControlService owner) { _owner = owner; }
            public int OnDeviceStateChanged(string deviceId, uint newState) { _owner.OnEndpointNotify(); return 0; }
            public int OnDeviceAdded(string deviceId) { _owner.OnEndpointNotify(); return 0; }
            public int OnDeviceRemoved(string deviceId) { _owner.OnEndpointNotify(); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string defaultDeviceId) { _owner.OnEndpointNotify(); return 0; }
            public int OnPropertyValueChanged(string deviceId, PROPERTYKEY key) { return 0; }
        }

        [ComImport]
        [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PROPERTYKEY key);
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
        }

        [ComImport]
        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPStruct)] Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out uint pdwState);
        }

        [ComImport]
        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [ComImport]
        [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bDefault, IntPtr ppFormat);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, bool bVisible);
        }

        [ComImport]
        [Guid("568B9108-44BF-40B4-9006-86AFE5B5A620")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfigVista
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr key, IntPtr pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int bVisible);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int GetChannelCount(out uint pnChannelCount);
            [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }
    }
}
