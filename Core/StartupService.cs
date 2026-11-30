using System;
using System.IO;
using Microsoft.Win32;
using Velopack.Locators;

namespace ZoneShot.Core
{
    public static class StartupService
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "ZoneShot";

        public static bool IsInstalled
        {
            get
            {
                try { return VelopackLocator.Current.CurrentlyInstalledVersion != null && !VelopackLocator.Current.IsPortable; }
                catch { return false; }
            }
        }

        public static string LaunchCommand(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable) || executable.Contains('"') || !Path.IsPathFullyQualified(executable))
                throw new ArgumentException("Le chemin de lancement doit être absolu.");
            return "\"" + executable + "\" --tray";
        }

        static string Executable()
        {
            string executable = Environment.ProcessPath;
            var folder = Directory.GetParent(executable);
            if (string.Equals(folder?.Name, "current", StringComparison.OrdinalIgnoreCase))
            {
                string stub = Path.Combine(folder.Parent.FullName, "ZoneShot.exe");
                if (File.Exists(stub)) return stub;
            }
            return executable;
        }

        public static bool IsEnabled
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return string.Equals(key?.GetValue(ValueName) as string, LaunchCommand(Executable()), StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SetEnabled(bool enabled)
        {
            if (!IsInstalled) throw new InvalidOperationException("Installe ZoneShot pour activer le lancement avec Windows.");
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, LaunchCommand(Executable()));
            else key.DeleteValue(ValueName, false);
        }

        public static void RemoveForCurrentInstall()
        {
            // Ne supprime pas le lancement d'une autre installation ou copie de test.
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (string.Equals(key?.GetValue(ValueName) as string, LaunchCommand(Executable()), StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(ValueName, false);
        }
    }
}
