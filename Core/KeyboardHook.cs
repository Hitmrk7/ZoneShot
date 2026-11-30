using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZoneShot.Core
{
    [Flags]
    public enum HotkeyMods { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

    // Écoute bas niveau du clavier, sur son propre fil.
    // C'est la seule méthode reçue en jeu (LoL bloque les raccourcis classiques),
    // et le clavier ne peut jamais ramer, même si le reste de l'appli est occupé.
    // Les événements sont levés sur le fil du hook : les abonnés doivent rendre la main vite.
    public sealed class KeyboardHook : IDisposable
    {
        public event Action HotkeyPressed;
        public event Action TextHotkeyPressed;
        public event Action EscapePressed;

        public volatile int HotkeyVk;
        public volatile int HotkeyModifiers;
        public volatile int TextHotkeyVk;
        public volatile int TextHotkeyModifiers;
        public Func<bool> SwallowEscape;

        Action<int, int> recorder;
        Thread thread;
        uint threadId;
        IntPtr hook;
        Native.LowLevelKeyboardProc proc; // gardé en champ pour ne pas être libéré par le GC

        public bool Start()
        {
            var ready = new ManualResetEventSlim();
            thread = new Thread(() =>
            {
                threadId = Native.GetCurrentThreadId();
                proc = Callback;
                hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
                ready.Set();
                Native.MSG msg;
                while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref msg);
                    Native.DispatchMessage(ref msg);
                }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            }) { IsBackground = true, Name = "ZoneShot clavier" };
            thread.Start();
            ready.Wait(2000);
            return hook != IntPtr.Zero;
        }

        // La prochaine touche (avec ses modificateurs) est envoyée à callback au lieu d'être traitée.
        public void RecordNext(Action<int, int> callback) { recorder = callback; }
        public void CancelRecord() { recorder = null; }

        public static int CurrentModifiers()
        {
            int m = 0;
            if (Native.KeyDown(Native.VK_CONTROL)) m |= (int)HotkeyMods.Ctrl;
            if (Native.KeyDown(Native.VK_SHIFT)) m |= (int)HotkeyMods.Shift;
            if (Native.KeyDown(Native.VK_MENU)) m |= (int)HotkeyMods.Alt;
            return m;
        }

        static bool IsModifierKey(int vk)
        {
            return vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == Native.VK_LWIN || vk == Native.VK_RWIN;
        }

        IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            int msg = wParam.ToInt32();
            if (nCode >= 0 && (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN))
            {
                var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)k.vkCode;

                Action<int, int> rec = recorder;
                if (rec != null && !IsModifierKey(vk))
                {
                    recorder = null;
                    rec(vk, CurrentModifiers());
                    return new IntPtr(1); // la touche enregistrée n'est transmise à personne
                }

                if (vk == Native.VK_ESCAPE && SwallowEscape != null && SwallowEscape())
                {
                    EscapePressed?.Invoke();
                    return new IntPtr(1);
                }

                if (!Native.KeyDown(Native.VK_LWIN) && !Native.KeyDown(Native.VK_RWIN))
                {
                    int mods = CurrentModifiers();
                    if (vk == HotkeyVk && mods == HotkeyModifiers) HotkeyPressed?.Invoke();
                    else if (vk == TextHotkeyVk && mods == TextHotkeyModifiers) TextHotkeyPressed?.Invoke();
                }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (threadId != 0) Native.PostThreadMessage(threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
