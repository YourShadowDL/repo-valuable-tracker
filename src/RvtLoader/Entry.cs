using System;
using System.IO;
using System.Reflection;

namespace RvtLoader
{
    /// <summary>
    /// Крошечный загрузчик, вызываемый из модульного инициализатора Sirenix.Serialization.dll.
    /// Лежит в REPO_Data\Managed, подгружает мод из Mods\RepoValuableTracker и разруливает его зависимости (Harmony).
    /// </summary>
    public static class Entry
    {
        public static void Init()
        {
            string modDir = null;
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(Entry).Assembly.Location);
                modDir = Path.GetFullPath(Path.Combine(asmDir, "..", "..", "Mods", "RepoValuableTracker"));

                AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
                {
                    try
                    {
                        string simple = new AssemblyName(args.Name).Name + ".dll";
                        string candidate = Path.Combine(modDir, simple);
                        if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
                    }
                    catch { /* ignore */ }
                    return null;
                };

                string modDll = Path.Combine(modDir, "RepoValuableTracker.dll");
                if (!File.Exists(modDll))
                {
                    WriteError(modDir, "RepoValuableTracker.dll not found: " + modDll);
                    return;
                }

                Assembly mod = Assembly.LoadFrom(modDll);
                Type plugin = mod.GetType("RepoValuableTracker.Plugin", false);
                if (plugin == null)
                {
                    WriteError(modDir, "Type RepoValuableTracker.Plugin not found in " + modDll);
                    return;
                }
                MethodInfo load = plugin.GetMethod("Load", BindingFlags.Public | BindingFlags.Static);
                if (load == null)
                {
                    WriteError(modDir, "Method Plugin.Load() not found");
                    return;
                }
                load.Invoke(null, null);
            }
            catch (TargetInvocationException tie)
            {
                WriteError(modDir, "Load failed: " + (tie.InnerException ?? tie));
            }
            catch (Exception ex)
            {
                WriteError(modDir, "Init failed: " + ex);
            }
        }

        private static void WriteError(string modDir, string text)
        {
            try
            {
                if (!string.IsNullOrEmpty(modDir) && !Directory.Exists(modDir)) Directory.CreateDirectory(modDir);
                string path = !string.IsNullOrEmpty(modDir)
                    ? Path.Combine(modDir, "load_error.log")
                    : Path.Combine(Path.GetTempPath(), "rvt_load_error.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + text + Environment.NewLine);
            }
            catch { /* ignore */ }
        }
    }
}
