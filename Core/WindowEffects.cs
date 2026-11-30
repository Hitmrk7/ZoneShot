using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZoneShot.Core
{
    public static class WindowEffects
    {
        // Thème sombre + effet Mica de Windows 11 (fond translucide teinté par le fond d'écran).
        // Sur Windows 10, on garde simplement le fond sombre uni.
        public static void ApplyMica(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            int round = 2;
            Native.DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE = arrondi

            int mica = 2;
            if (Native.DwmSetWindowAttribute(hwnd, 38, ref mica, sizeof(int)) == 0) // DWMWA_SYSTEMBACKDROP_TYPE
            {
                window.Background = Brushes.Transparent;
                HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                var margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);

                // Sinon Windows dessine ses propres boutons (réduire, agrandir, fermer) sous les nôtres.
                const int GWL_STYLE = -16, WS_SYSMENU = 0x00080000;
                long style = Native.GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
                Native.SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style & ~WS_SYSMENU));
            }
        }
    }
}
