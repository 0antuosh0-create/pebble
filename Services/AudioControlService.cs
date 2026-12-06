using System;
using System.Runtime.InteropServices;

namespace Pebble.Services
{
    public class AudioStatus
    {
        public bool Available { get; set; }
        public double VolumePercent { get; set; }
        public bool IsMuted { get; set; }
    }

    public class AudioControlService
    {
        private static readonly Guid ClsidDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IidAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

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

                return new AudioStatus
                {
                    Available = true,
                    VolumePercent = Math.Max(0.0, Math.Min(100.0, scalar * 100.0)),
                    IsMuted = muted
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
                if (device != null)
                {
                    try { Marshal.ReleaseComObject(device); } catch { }
                }
                if (enumerator != null)
                {
                    try { Marshal.ReleaseComObject(enumerator); } catch { }
                }
            }
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPStruct)] Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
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
