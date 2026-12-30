using System;

namespace Pebble.Services
{
    public enum FocusTimerState
    {
        Idle = 0,
        Running = 1,
        Paused = 2
    }

    public class FocusTimerService
    {
        private int _totalSeconds;
        private int _remainingSeconds;
        private DateTime _targetEndUtc = DateTime.MaxValue;

        public FocusTimerState State { get; private set; }
        public int ActivePresetMinutes { get; private set; }

        public int RemainingSeconds
        {
            get { return _remainingSeconds; }
        }

        public int TotalSeconds
        {
            get { return _totalSeconds; }
        }

        public FocusTimerService()
        {
            ActivePresetMinutes = 25;
            _totalSeconds = 25 * 60;
            _remainingSeconds = _totalSeconds;
            State = FocusTimerState.Idle;
        }

        public void SelectPreset(int minutes, DateTime utcNow, bool autoStart)
        {
            int clamped = Math.Max(1, Math.Min(180, minutes));
            ActivePresetMinutes = clamped;
            _totalSeconds = clamped * 60;
            _remainingSeconds = _totalSeconds;
            if (autoStart)
            {
                State = FocusTimerState.Running;
                _targetEndUtc = utcNow.AddSeconds(_remainingSeconds);
            }
            else
            {
                State = FocusTimerState.Idle;
                _targetEndUtc = DateTime.MaxValue;
            }
        }

        public void ToggleStartPause(DateTime utcNow)
        {
            if (State == FocusTimerState.Running)
            {
                SyncRemaining(utcNow);
                State = FocusTimerState.Paused;
                _targetEndUtc = DateTime.MaxValue;
            }
            else
            {
                if (_remainingSeconds <= 0)
                {
                    _remainingSeconds = _totalSeconds > 0 ? _totalSeconds : (ActivePresetMinutes * 60);
                }
                State = FocusTimerState.Running;
                _targetEndUtc = utcNow.AddSeconds(_remainingSeconds);
            }
        }

        public void Reset()
        {
            _totalSeconds = ActivePresetMinutes * 60;
            _remainingSeconds = _totalSeconds;
            State = FocusTimerState.Idle;
            _targetEndUtc = DateTime.MaxValue;
        }

        public bool Tick(DateTime utcNow)
        {
            if (State != FocusTimerState.Running)
            {
                return false;
            }

            SyncRemaining(utcNow);
            if (_remainingSeconds <= 0)
            {
                _remainingSeconds = 0;
                State = FocusTimerState.Idle;
                _targetEndUtc = DateTime.MaxValue;
                return true;
            }
            return false;
        }

        private void SyncRemaining(DateTime utcNow)
        {
            if (_targetEndUtc == DateTime.MaxValue) return;
            double secs = (_targetEndUtc - utcNow).TotalSeconds;
            _remainingSeconds = Math.Max(0, (int)Math.Ceiling(secs));
        }

        public string FormatRemaining()
        {
            int secs = Math.Max(0, _remainingSeconds);
            int mins = secs / 60;
            int rem = secs % 60;
            return string.Format("{0:D2}:{1:D2}", mins, rem);
        }
    }
}
