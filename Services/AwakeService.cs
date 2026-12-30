using System;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public class AwakeService
    {
        public AwakeModePreference CurrentMode { get; private set; }
        public int DurationMinutes { get; private set; }
        public DateTime ExpiresAtUtc { get; private set; }
        public uint LastExecutionFlags { get; private set; }

        public AwakeService()
        {
            CurrentMode = AwakeModePreference.Off;
            ExpiresAtUtc = DateTime.MaxValue;
        }

        public static uint ComputeFlags(AwakeModePreference mode)
        {
            switch (mode)
            {
                case AwakeModePreference.KeepDisplayAwake:
                    return NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED | NativeMethods.ES_DISPLAY_REQUIRED;
                case AwakeModePreference.KeepSystemAwake:
                    return NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED;
                default:
                    return NativeMethods.ES_CONTINUOUS;
            }
        }

        public bool Apply(AwakeModePreference mode, int durationMinutes, DateTime utcNow)
        {
            CurrentMode = mode;
            DurationMinutes = durationMinutes;

            if (mode == AwakeModePreference.Off || durationMinutes <= 0)
            {
                ExpiresAtUtc = DateTime.MaxValue;
            }
            else
            {
                ExpiresAtUtc = utcNow.AddMinutes(durationMinutes);
            }

            uint flags = ComputeFlags(mode);
            LastExecutionFlags = flags;
            try
            {
                uint prev = NativeMethods.SetThreadExecutionState(flags);
                return prev != 0 || mode == AwakeModePreference.Off;
            }
            catch
            {
                return false;
            }
        }

        public bool Tick(DateTime utcNow)
        {
            if (CurrentMode == AwakeModePreference.Off || ExpiresAtUtc == DateTime.MaxValue)
            {
                return false;
            }
            if (utcNow >= ExpiresAtUtc)
            {
                Apply(AwakeModePreference.Off, DurationMinutes, utcNow);
                return true;
            }
            return false;
        }

        public void ResetOnExit()
        {
            Apply(AwakeModePreference.Off, 0, DateTime.UtcNow);
        }

        public string FormatRemainingBadge(DateTime utcNow)
        {
            if (CurrentMode == AwakeModePreference.Off)
            {
                return string.Empty;
            }
            if (ExpiresAtUtc == DateTime.MaxValue)
            {
                return "∞";
            }
            TimeSpan rem = ExpiresAtUtc - utcNow;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            if (rem.TotalMinutes >= 60)
            {
                return string.Format("{0}h{1:D2}m", (int)rem.TotalHours, rem.Minutes);
            }
            return string.Format("{0}m", Math.Max(1, (int)Math.Ceiling(rem.TotalMinutes)));
        }
    }
}
