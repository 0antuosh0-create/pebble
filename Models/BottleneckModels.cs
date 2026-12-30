using System;

namespace Pebble.Models
{
    public enum BottleneckKind
    {
        None = 0,
        HighRam = 1,
        HighCpu = 2,
        GpuVram = 3,
        GpuTemp = 4,
        LowDiskSpace = 5
    }

    public enum BottleneckActionType
    {
        None = 0,
        WslShutdown = 1,
        KillProcessGroup = 2,
        OpenTaskManager = 3,
        OpenStorageCleanup = 4
    }

    public class BottleneckAlert
    {
        public BottleneckKind Kind { get; set; }
        public int SeverityLevel { get; set; } // 1 = Warning, 2 = Critical
        public string Title { get; set; }
        public string PillText { get; set; }
        public string CulpritDisplayName { get; set; }
        public string CulpritProcessKey { get; set; }
        public string CulpritMetricText { get; set; }
        public string Suggestion { get; set; }
        public BottleneckActionType ActionType { get; set; }
        public string ActionLabel { get; set; }
        public string CommandText { get; set; }
        public bool RequiresConfirmation { get; set; }
        public bool IsProtectedSystem { get; set; }
        public int[] TargetPids { get; set; }
        public DateTime TriggeredAtUtc { get; set; }

        public BottleneckAlert()
        {
            TargetPids = new int[0];
        }
    }
}
