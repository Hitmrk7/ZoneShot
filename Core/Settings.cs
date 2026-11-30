using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace ZoneShot.Core
{
    // Réglages enregistrés dans %APPDATA%\ZoneShot\settings.json.
    public class Settings
    {
        public int HotkeyVk { get; set; } = 0x41; // A
        public int HotkeyModifiers { get; set; } = (int)(HotkeyMods.Ctrl | HotkeyMods.Shift);
        // « Copier le texte d'une zone » (OCR) : Maj + Alt + T par défaut.
        public int TextHotkeyVk { get; set; } = 0x54; // T
        public int TextHotkeyModifiers { get; set; } = (int)(HotkeyMods.Shift | HotkeyMods.Alt);
        public string CaptureFolder { get; set; }
        public bool ShowPreview { get; set; } = true;
        public int PreviewSeconds { get; set; } = 6;
        public bool AutomaticUpdates { get; set; } = true;

        // Habillage par défaut dans l'éditeur.
        public bool BeautifyByDefault { get; set; } = false;
        public int BackgroundIndex { get; set; } = 0;
        public int Padding { get; set; } = 64;
        public int Radius { get; set; } = 12;
        public int Shadow { get; set; } = 50;
        public List<AppearancePreset> Styles { get; set; } = new List<AppearancePreset>();

        public static Settings Current { get; set; } = new Settings();

        static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZoneShot", "settings.json");

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            }
            catch (Exception ex) { Log.Error("Lecture des réglages impossible : " + ex.Message); }
            return new Settings();
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
                return true;
            }
            catch (Exception ex) { Log.Error("Enregistrement des réglages impossible : " + ex.Message); return false; }
        }

        public string HotkeyLabel { get { return FormatHotkey(HotkeyVk, HotkeyModifiers); } }
        public string TextHotkeyLabel { get { return FormatHotkey(TextHotkeyVk, TextHotkeyModifiers); } }

        public static string FormatHotkey(int vk, int mods)
        {
            var parts = new List<string>();
            if ((mods & (int)HotkeyMods.Ctrl) != 0) parts.Add("Ctrl");
            if ((mods & (int)HotkeyMods.Shift) != 0) parts.Add("Maj");
            if ((mods & (int)HotkeyMods.Alt) != 0) parts.Add("Alt");
            parts.Add(KeyName(vk));
            return string.Join(" + ", parts);
        }

        public static string KeyName(int vk)
        {
            Key key = KeyInterop.KeyFromVirtualKey(vk);
            if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Pavé " + (int)(key - Key.NumPad0);
            switch (key)
            {
                case Key.Snapshot: return "Impr. écran";
                case Key.Space: return "Espace";
                case Key.Return: return "Entrée";
                case Key.Back: return "Retour arrière";
                case Key.Insert: return "Inser";
                case Key.Delete: return "Suppr";
                case Key.Home: return "Début";
                case Key.End: return "Fin";
                case Key.PageUp: return "Page préc.";
                case Key.PageDown: return "Page suiv.";
                case Key.Pause: return "Pause";
                case Key.Scroll: return "Arrêt défil.";
                case Key.Left: return "←";
                case Key.Right: return "→";
                case Key.Up: return "↑";
                case Key.Down: return "↓";
                case Key.None: return "Touche " + vk;
                default: return key.ToString();
            }
        }

        // Touches acceptées seules, sans Ctrl / Maj / Alt.
        public static bool CanBeUsedAlone(int vk)
        {
            Key key = KeyInterop.KeyFromVirtualKey(vk);
            return (key >= Key.F1 && key <= Key.F24) || key == Key.Snapshot || key == Key.Pause
                || key == Key.Scroll || key == Key.Insert;
        }
    }

    // Journal des erreurs uniquement (%APPDATA%\ZoneShot\ZoneShot.log).
    public static class Log
    {
        static readonly object Gate = new object();
        static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZoneShot", "ZoneShot.log");

        public static void Error(string msg)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
                }
                catch { }
            }
        }
    }
}
