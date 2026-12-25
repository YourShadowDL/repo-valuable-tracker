using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace RepoValuableTracker
{
    /// <summary>Простая замена BepInEx.ConfigEntry: значение + сохранение в ini-файл.</summary>
    public sealed class ModConfigEntry<T>
    {
        internal string Section;
        internal string Key;
        internal string Description;
        internal T DefaultValue;
        private T _value;

        public T Value
        {
            get { return _value; }
            set { _value = value; }
        }

        internal void ResetToDefault()
        {
            _value = DefaultValue;
        }

        internal bool TryParse(string raw, out T result)
        {
            result = DefaultValue;
            try
            {
                if (typeof(T) == typeof(bool))
                {
                    bool b;
                    if (!bool.TryParse(raw, out b)) return false;
                    result = (T)(object)b;
                    return true;
                }
                if (typeof(T) == typeof(int))
                {
                    int i;
                    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return false;
                    result = (T)(object)i;
                    return true;
                }
                if (typeof(T) == typeof(float))
                {
                    float f;
                    if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return false;
                    result = (T)(object)f;
                    return true;
                }
                if (typeof(T) == typeof(string))
                {
                    result = (T)(object)raw;
                    return true;
                }
            }
            catch { /* ignore */ }
            return false;
        }

        internal string Format()
        {
            if (typeof(T) == typeof(bool)) return ((bool)(object)_value) ? "true" : "false";
            if (typeof(T) == typeof(float)) return ((float)(object)_value).ToString("0.###", CultureInfo.InvariantCulture);
            if (typeof(T) == typeof(int)) return ((int)(object)_value).ToString(CultureInfo.InvariantCulture);
            return Convert.ToString(_value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    /// <summary>Совместимая замена BepInEx.Logging.ManualLogSource.</summary>
    public sealed class ModLogger
    {
        internal void LogInfo(string message) { Plugin.LogInfo(message); }
        internal void LogWarning(string message) { Plugin.LogWarning(message); }
        internal void LogError(string message) { Plugin.LogError(message); }
    }

    public static class Plugin
    {
        public const string Guid = "com.temporalcontainment.repovaluabletracker";
        public const string Name = "REPO Level Valuables Tracker";
        public const string Version = "1.0.2";

        internal static readonly ModLogger Log = new ModLogger();

        internal static ModConfigEntry<bool> CfgEnabled;
        internal static ModConfigEntry<bool> CfgDebugLog;

        internal static ModConfigEntry<string> CfgToggleKey;
        internal static ModConfigEntry<string> CfgLanguage;
        internal static ModConfigEntry<string> CfgPosition;
        internal static ModConfigEntry<int> CfgOffsetX;
        internal static ModConfigEntry<int> CfgOffsetY;
        internal static ModConfigEntry<float> CfgScale;
        internal static ModConfigEntry<bool> CfgShowHeader;
        internal static ModConfigEntry<bool> CfgShowZone;
        internal static ModConfigEntry<bool> CfgShowSold;
        internal static ModConfigEntry<bool> CfgShowBroken;
        internal static ModConfigEntry<bool> CfgShowWear;

        internal static string ModDir;
        internal static string ConfigPath;
        internal static string LogPath;

        private static readonly List<ModConfigEntryBase> Entries = new List<ModConfigEntryBase>();
        private static readonly object LogLock = new object();
        private static Harmony _harmony;
        private static bool _loaded;

        private abstract class ModConfigEntryBase
        {
            internal abstract string Section { get; }
            internal abstract string Key { get; }
            internal abstract string Description { get; }
            internal abstract void ResetToDefault();
            internal abstract bool TrySet(string raw);
            internal abstract string FormatValue();
        }

        private sealed class EntryAdapter<T> : ModConfigEntryBase
        {
            private readonly ModConfigEntry<T> _entry;
            public EntryAdapter(ModConfigEntry<T> entry) { _entry = entry; }
            internal override string Section { get { return _entry.Section; } }
            internal override string Key { get { return _entry.Key; } }
            internal override string Description { get { return _entry.Description; } }
            internal override void ResetToDefault() { _entry.ResetToDefault(); }
            internal override bool TrySet(string raw)
            {
                T val;
                if (!_entry.TryParse(raw, out val)) return false;
                _entry.Value = val;
                return true;
            }
            internal override string FormatValue() { return _entry.Format(); }
        }

        private static ModConfigEntry<T> Define<T>(string section, string key, T defaultValue, string description)
        {
            var e = new ModConfigEntry<T>
            {
                Section = section,
                Key = key,
                DefaultValue = defaultValue,
                Description = description
            };
            e.ResetToDefault();
            Entries.Add(new EntryAdapter<T>(e));
            return e;
        }

        /// <summary>Точка входа для RvtLoader (вызывается из модульного инициализатора Sirenix.Serialization.dll).</summary>
        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                ModDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (string.IsNullOrEmpty(ModDir)) ModDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Mods", "RepoValuableTracker");
                ConfigPath = Path.Combine(ModDir, "RepoValuableTracker.cfg");
                LogPath = Path.Combine(ModDir, "RepoValuableTracker.log");

                InitConfig();

                LogInfo(Name + " v" + Version + " loaded (standalone). Toggle key: " + CfgToggleKey.Value);

                _harmony = new Harmony(Guid);
                _harmony.PatchAll(typeof(Patches).Assembly);

                var go = new GameObject("RVT_Tracker");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<TrackerBehaviour>();

                Application.quitting += OnQuitting;
            }
            catch (Exception ex)
            {
                LogError("Ошибка загрузки мода: " + ex);
            }
        }

        private static void OnQuitting()
        {
            try { _harmony?.UnpatchSelf(); } catch { /* ignore */ }
        }

        private static void InitConfig()
        {
            CfgEnabled = Define("General", "Enabled", true,
                "Включён ли мод (HUD трекера ценностей).");
            CfgDebugLog = Define("General", "DebugLog", true,
                "Подробный лог событий (регистрация вещей, изменение цены, зоны квоты, поломка/сдача). После проверки можно отключить.");

            CfgToggleKey = Define("HUD", "ToggleKey", "F8",
                "Клавиша показа/скрытия HUD (имена Unity Input System: F8, F9, Tab и т.п.).");
            CfgLanguage = Define("HUD", "Language", "ru",
                "Язык HUD: ru или en.");
            CfgPosition = Define("HUD", "Position", "TopRight",
                "Угол панели: TopRight, TopLeft, BottomRight, BottomLeft.");
            CfgOffsetX = Define("HUD", "OffsetX", 24,
                "Отступ по горизонтали от края (в пикселях 1080p, масштабируется).");
            CfgOffsetY = Define("HUD", "OffsetY", 24,
                "Отступ по вертикали от края (в пикселях 1080p, масштабируется).");
            CfgScale = Define("HUD", "Scale", 1.0f,
                "Масштаб панели (0.6 - 2.0).");
            CfgShowHeader = Define("HUD", "ShowHeader", true,
                "Показывать заголовок панели.");
            CfgShowZone = Define("HUD", "ShowZoneRow", true,
                "Показывать строку «У квоты» (вещи в зоне извлечения).");
            CfgShowSold = Define("HUD", "ShowSoldRow", true,
                "Показывать строку «Сдано».");
            CfgShowBroken = Define("HUD", "ShowBrokenRow", true,
                "Показывать строку «Сломано» (появляется, когда что-то потеряно).");
            CfgShowWear = Define("HUD", "ShowWearRow", true,
                "Показывать строку «Просела цена» (накопленная за уровень просадка цены от повреждений).");

            bool existed = File.Exists(ConfigPath);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (existed)
            {
                try
                {
                    string section = "";
                    foreach (var rawLine in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            section = line.Substring(1, line.Length - 2).Trim();
                            continue;
                        }
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        string id = section + "." + key;
                        for (int i = 0; i < Entries.Count; i++)
                        {
                            var e = Entries[i];
                            if (!string.Equals(e.Section, section, StringComparison.OrdinalIgnoreCase)) continue;
                            if (!string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)) continue;
                            if (e.TrySet(val)) found.Add(id);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogError("Не удалось прочитать конфиг " + ConfigPath + ": " + ex.Message);
                }
            }

            // Если файла нет или в нём не хватает ключей — дописываем недостающие.
            if (!existed || found.Count < Entries.Count)
            {
                try
                {
                    var sb = new StringBuilder();
                    if (!existed)
                    {
                        sb.AppendLine("# REPO Level Valuables Tracker — настройки (изменения применяются после перезапуска игры).");
                        sb.AppendLine();
                    }
                    else if (File.Exists(ConfigPath))
                    {
                        sb.Append(File.ReadAllText(ConfigPath, Encoding.UTF8));
                        if (sb.Length > 0 && !sb.ToString().EndsWith("\n")) sb.AppendLine();
                    }
                    string lastSection = null;
                    for (int i = 0; i < Entries.Count; i++)
                    {
                        var e = Entries[i];
                        if (found.Contains(e.Section + "." + e.Key)) continue;
                        if (!existed ? false : string.Equals(lastSection, e.Section, StringComparison.OrdinalIgnoreCase)) { }
                        // Проверяем, есть ли уже секция в файле.
                        bool hasSection = existed && File.Exists(ConfigPath) &&
                            File.ReadAllText(ConfigPath, Encoding.UTF8).Contains("[" + e.Section + "]");
                        if (!hasSection && !string.Equals(lastSection, e.Section, StringComparison.OrdinalIgnoreCase))
                        {
                            sb.AppendLine("[" + e.Section + "]");
                            lastSection = e.Section;
                        }
                        sb.AppendLine("# " + e.Description);
                        sb.AppendLine(e.Key + " = " + e.FormatValue());
                        sb.AppendLine();
                    }
                    File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    LogError("Не удалось записать конфиг " + ConfigPath + ": " + ex.Message);
                }
            }
        }

        internal static void LogInfo(string message) { WriteLog("Info", message, false); }
        internal static void LogWarning(string message) { WriteLog("Warning", message, false); }
        internal static void LogError(string message) { WriteLog("Error", message, true); }

        private static void WriteLog(string level, string message, bool echoToUnity)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [" + level + "] " + message;
            try
            {
                lock (LogLock)
                {
                    if (!string.IsNullOrEmpty(LogPath))
                    {
                        File.AppendAllText(LogPath, line + Environment.NewLine, new UTF8Encoding(false));
                    }
                }
            }
            catch { /* ignore */ }
            try
            {
                if (echoToUnity || level == "Error")
                {
                    UnityEngine.Debug.Log("[RVT] " + message);
                }
            }
            catch { /* ignore */ }
        }
    }
}
