using System;
using System.Collections.Generic;
using Pebble.Models;

namespace Pebble.Services
{
    public class PersonalityService
    {
        private readonly Random _rng = new Random();
        private string _currentWhisper = "Everything seems suspiciously calm.";
        private DateTime _lastChangedUtc = DateTime.MinValue;
        private string _lastBucket = string.Empty;

        public string GetContextualWhisper(
            SystemSnapshot sys,
            WeatherSnapshot weather,
            NetworkSnapshot net,
            DevActivitySnapshot dev)
        {
            string bucket;
            List<string> candidates = BuildCandidates(sys, weather, net, dev, out bucket);

            DateTime now = DateTime.UtcNow;
            bool bucketChanged = !string.Equals(bucket, _lastBucket, StringComparison.Ordinal);
            bool expired = (now - _lastChangedUtc).TotalSeconds >= 50;

            if (bucketChanged || expired || string.IsNullOrEmpty(_currentWhisper))
            {
                _lastBucket = bucket;
                _lastChangedUtc = now;
                if (candidates.Count > 0)
                {
                    _currentWhisper = candidates[_rng.Next(candidates.Count)];
                }
            }

            return _currentWhisper;
        }

        private static List<string> BuildCandidates(
            SystemSnapshot sys,
            WeatherSnapshot weather,
            NetworkSnapshot net,
            DevActivitySnapshot dev,
            out string bucket)
        {
            List<string> list = new List<string>();
            int hour = DateTime.Now.Hour;

            if (net != null && !net.IsConnected)
            {
                bucket = "offline";
                list.Add("Flying offline for a bit.");
                list.Add("No Wi-Fi, no distractions.");
                return list;
            }

            if (sys != null && sys.HasBattery && !sys.IsCharging && sys.BatteryPercent <= 18)
            {
                bucket = "battery_low";
                list.Add("Running on fumes — charger soon?");
                list.Add("Battery is eyeing the power outlet.");
                return list;
            }

            if (sys != null && sys.RamPercent >= 85)
            {
                bucket = "ram_high";
                list.Add("Your RAM is having a difficult day.");
                list.Add("Memory is packed tighter than a suitcase.");
                return list;
            }

            if (sys != null && sys.CpuPercent >= 78)
            {
                bucket = "cpu_high";
                list.Add("Fans are earning their rent right now.");
                list.Add("Processor is sprinting. Hydrate?");
                return list;
            }

            if (dev != null && dev.ActiveCount >= 3)
            {
                bucket = "dev_busy";
                list.Add(string.Format("{0} dev processes are currently plotting something.", dev.ActiveCount));
                list.Add("Terminal energy is strong today.");
                if (hour >= 0 && hour < 5)
                {
                    list.Add("Late-night shipping hours.");
                }
                return list;
            }

            if (weather != null && weather.Available)
            {
                if (weather.WeatherCode >= 61 && weather.WeatherCode <= 82)
                {
                    bucket = "rain";
                    list.Add("Good excuse to stay inside and build things.");
                    list.Add("Rain outside, steady hum inside.");
                    return list;
                }
                if (weather.WeatherCode >= 95)
                {
                    bucket = "storm";
                    list.Add("Thunder outside — maybe save your work.");
                    return list;
                }
            }

            if (hour >= 0 && hour < 5)
            {
                bucket = "late_night";
                list.Add("Still awake? Even the CPU wants a nap.");
                list.Add("Quiet hours on the desktop.");
                return list;
            }

            if (hour >= 6 && hour < 10)
            {
                bucket = "morning";
                list.Add("Fresh morning, clean desk.");
                list.Add("Everything seems suspiciously calm.");
                return list;
            }

            bucket = "calm";
            list.Add("Everything seems suspiciously calm.");
            list.Add("All systems quietly minding their business.");
            list.Add("Nothing is on fire. Nice.");
            return list;
        }
    }
}
