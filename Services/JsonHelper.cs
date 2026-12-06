using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace Pebble.Services
{
    public static class JsonHelper
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer
        {
            MaxJsonLength = 8 * 1024 * 1024
        };

        public static string Serialize(object value)
        {
            return Serializer.Serialize(value);
        }

        public static T Deserialize<T>(string json)
        {
            return Serializer.Deserialize<T>(json);
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            return Serializer.Deserialize<Dictionary<string, object>>(json);
        }

        public static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key))
            {
                return null;
            }
            return parent[key] as Dictionary<string, object>;
        }

        public static object[] GetArray(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key))
            {
                return null;
            }
            object val = parent[key];
            if (val is object[])
            {
                return (object[])val;
            }
            ArrayList list = val as ArrayList;
            if (list != null)
            {
                return list.ToArray();
            }
            return null;
        }

        public static string GetString(Dictionary<string, object> parent, string key, string fallback)
        {
            if (parent == null || !parent.ContainsKey(key) || parent[key] == null)
            {
                return fallback;
            }
            return Convert.ToString(parent[key], CultureInfo.InvariantCulture);
        }

        public static double GetDouble(Dictionary<string, object> parent, string key, double fallback)
        {
            if (parent == null || !parent.ContainsKey(key) || parent[key] == null)
            {
                return fallback;
            }
            double result;
            if (double.TryParse(Convert.ToString(parent[key], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out result))
            {
                return result;
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> parent, string key, int fallback)
        {
            if (parent == null || !parent.ContainsKey(key) || parent[key] == null)
            {
                return fallback;
            }
            int result;
            if (int.TryParse(Convert.ToString(parent[key], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out result))
            {
                return result;
            }
            double d;
            if (double.TryParse(Convert.ToString(parent[key], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out d))
            {
                return (int)Math.Round(d);
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> parent, string key, bool fallback)
        {
            if (parent == null || !parent.ContainsKey(key) || parent[key] == null)
            {
                return fallback;
            }
            if (parent[key] is bool)
            {
                return (bool)parent[key];
            }
            bool result;
            if (bool.TryParse(Convert.ToString(parent[key], CultureInfo.InvariantCulture), out result))
            {
                return result;
            }
            return fallback;
        }
    }
}
