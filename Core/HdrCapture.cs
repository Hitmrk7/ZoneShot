using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ZoneShot.Core
{
    // Écrans en HDR : GDI (CopyFromScreen) n'a que 8 bits par couleur et coupe tout ce qui
    // dépasse le blanc SDR, d'où des captures cramées et délavées. Ici on relit l'image déjà
    // composée par Windows en 16 bits flottants (duplication du bureau DXGI, API officielle
    // de capture : rien n'est injecté dans le jeu ni accroché à DirectX), puis on la ramène
    // en SDR. Les écrans SDR gardent la capture GDI, inchangée.
    internal static unsafe class HdrCapture
    {
        // Remplace dans `shot` (qui couvre `virt`) la zone de chaque écran en HDR.
        // Ne lève jamais : en cas d'échec, la capture GDI reste telle quelle.
        // Renvoie le nombre d'écrans HDR convertis.
        public static int Apply(Bitmap shot, Rectangle virt)
        {
            try { lock (Gate) return ApplyCore(shot, virt); }
            catch (Exception ex) { Log.Error("Capture HDR : " + ex.Message); return 0; }
        }

        // Créer un périphérique Direct3D prend ~250 ms : on le prépare en arrière-plan au
        // démarrage (seulement si un écran est en HDR) et on le garde pour les captures.
        public static void Prewarm()
        {
            try { lock (Gate) ApplyCore(null, Rectangle.Empty); }
            catch (Exception ex) { Log.Error("Capture HDR (préparation) : " + ex.Message); }
        }

        static readonly object Gate = new object();

        static int ApplyCore(Bitmap shot, Rectangle virt)
        {
            int converted = 0;
            Guid iidFactory = IID_IDXGIFactory1;
            if (CreateDXGIFactory1(ref iidFactory, out IntPtr factory) < 0 || factory == IntPtr.Zero) return 0;
            try
            {
                for (uint a = 0; ; a++)
                {
                    IntPtr adapter;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(factory, 7))(factory, a, &adapter) < 0) break;
                    try
                    {
                        for (uint o = 0; ; o++)
                        {
                            IntPtr output;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(adapter, 7))(adapter, o, &output) < 0) break;
                            try { if (TryOutput(adapter, output, shot, virt)) converted++; }
                            catch (Exception ex) { Log.Error("Capture HDR d'un écran : " + ex.Message); }
                            finally { Release(output); }
                        }
                    }
                    finally { Release(adapter); }
                }
            }
            finally { Release(factory); }
            return converted;
        }

        static bool TryOutput(IntPtr adapter, IntPtr output, Bitmap shot, Rectangle virt)
        {
            IntPtr output6 = QueryInterface(output, IID_IDXGIOutput6);
            if (output6 == IntPtr.Zero) return false; // Windows trop ancien : pas de HDR de bureau.
            byte* desc = stackalloc byte[256];
            new Span<byte>(desc, 256).Clear();
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(output6, 27))(output6, desc);
            Release(output6);
            if (hr < 0) return false;

            uint colorSpace = *(uint*)(desc + 100);
            if (colorSpace != DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020) return false; // écran SDR
            if (*(int*)(desc + 80) == 0) return false; // pas rattaché au bureau
            string deviceName = new string((char*)desc).TrimEnd('\0');
            var bounds = Rectangle.FromLTRB(*(int*)(desc + 64), *(int*)(desc + 68), *(int*)(desc + 72), *(int*)(desc + 76));
            uint rotation = *(uint*)(desc + 84);
            if (rotation > 1)
            {
                Log.Error("Capture HDR : écran pivoté non géré (" + deviceName + "), capture classique conservée.");
                return false;
            }
            if (shot == null) return Device(adapter, false, out _, out _); // préparation seule
            Rectangle target = Rectangle.Intersect(bounds, virt);
            if (target.Width <= 0 || target.Height <= 0) return false;

            float sdrWhite = SdrWhiteScale(deviceName);
            return CaptureOutput(adapter, output, bounds, target, sdrWhite, shot, virt, deviceName);
        }

        static bool CaptureOutput(IntPtr adapter, IntPtr output, Rectangle bounds, Rectangle target, float sdrWhite,
                                  Bitmap shot, Rectangle virt, string deviceName)
        {
            IntPtr device = IntPtr.Zero, context = IntPtr.Zero, output5 = IntPtr.Zero, dupl = IntPtr.Zero;
            IntPtr resource = IntPtr.Zero, texture = IntPtr.Zero, staging = IntPtr.Zero;
            bool frameHeld = false, mapped = false;
            try
            {
                if (!Device(adapter, false, out device, out context)) { Fail(deviceName, "création du périphérique Direct3D", 0); return false; }

                output5 = QueryInterface(output, IID_IDXGIOutput5);
                if (output5 == IntPtr.Zero) return false;
                uint format = DXGI_FORMAT_R16G16B16A16_FLOAT;
                IntPtr d;
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint*, IntPtr*, int>)Vt(output5, 26))(output5, device, 0, 1, &format, &d);
                if (hr < 0 && Device(adapter, true, out device, out context)) // périphérique gardé devenu invalide (pilote réinitialisé…)
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint*, IntPtr*, int>)Vt(output5, 26))(output5, device, 0, 1, &format, &d);
                if (hr < 0) { Fail(deviceName, "duplication de l'écran", hr); return false; }
                dupl = d;

                // La première image après la création contient le bureau entier.
                byte* info = stackalloc byte[64];
                for (int attempt = 0; attempt < 5 && !frameHeld; attempt++)
                {
                    new Span<byte>(info, 64).Clear();
                    IntPtr res;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, IntPtr*, int>)Vt(dupl, 8))(dupl, attempt == 0 ? 250u : 60u, info, &res);
                    if (hr == DXGI_ERROR_WAIT_TIMEOUT) continue;
                    if (hr < 0) { Fail(deviceName, "lecture de l'image", hr); return false; }
                    if (*(long*)info == 0) // pas d'image composée (seulement la souris)
                    {
                        Release(res);
                        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(dupl, 14))(dupl);
                        continue;
                    }
                    resource = res;
                    frameHeld = true;
                }
                if (!frameHeld) { Fail(deviceName, "aucune image reçue", 0); return false; }

                texture = QueryInterface(resource, IID_ID3D11Texture2D);
                if (texture == IntPtr.Zero) return false;
                uint* td = stackalloc uint[11];
                ((delegate* unmanaged[Stdcall]<IntPtr, uint*, void>)Vt(texture, 10))(texture, td);
                int width = (int)td[0], height = (int)td[1];
                if (td[4] != DXGI_FORMAT_R16G16B16A16_FLOAT || width != bounds.Width || height != bounds.Height)
                {
                    Fail(deviceName, "format inattendu " + td[4] + " " + width + "x" + height, 0);
                    return false;
                }

                // Copie vers une texture lisible par le processeur.
                td[2] = 1;            // MipLevels
                td[3] = 1;            // ArraySize
                td[5] = 1; td[6] = 0; // SampleDesc
                td[7] = D3D11_USAGE_STAGING;
                td[8] = 0;            // BindFlags
                td[9] = D3D11_CPU_ACCESS_READ;
                td[10] = 0;           // MiscFlags
                IntPtr st;
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr, IntPtr*, int>)Vt(device, 5))(device, td, IntPtr.Zero, &st);
                if (hr < 0) { Fail(deviceName, "texture de lecture", hr); return false; }
                staging = st;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Vt(context, 47))(context, staging, texture);

                byte* map = stackalloc byte[16];
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, byte*, int>)Vt(context, 14))(context, staging, 0, D3D11_MAP_READ, 0, map);
                if (hr < 0) { Fail(deviceName, "lecture de la texture", hr); return false; }
                mapped = true;
                byte* pixels = *(byte**)map;
                int rowPitch = *(int*)(map + 8);

                // Zone de l'écran visible dans la capture (normalement l'écran entier).
                byte* src = pixels + (long)(target.Y - bounds.Y) * rowPitch + (long)(target.X - bounds.X) * 8;
                var lockRect = new Rectangle(target.X - virt.X, target.Y - virt.Y, target.Width, target.Height);
                BitmapData data = shot.LockBits(lockRect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    ToneMap((ushort*)src, rowPitch, (byte*)data.Scan0, data.Stride, target.Width, target.Height, sdrWhite);
                }
                finally { shot.UnlockBits(data); }
                return true;
            }
            finally
            {
                if (mapped) ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Vt(context, 15))(context, staging, 0);
                Release(staging);
                Release(texture);
                Release(resource);
                if (frameHeld) ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(dupl, 14))(dupl);
                Release(dupl);
                Release(output5);
                // device et context restent gardés pour les captures suivantes.
            }
        }

        // Périphérique Direct3D gardé par carte graphique (clé : LUID de l'adaptateur).
        static readonly System.Collections.Generic.Dictionary<long, (IntPtr Device, IntPtr Context)> Devices = new();

        static bool Device(IntPtr adapter, bool recreate, out IntPtr device, out IntPtr context)
        {
            device = context = IntPtr.Zero;
            byte* desc = stackalloc byte[512];
            if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(adapter, 8))(adapter, desc) < 0) return false;
            long luid = *(long*)(desc + 296); // DXGI_ADAPTER_DESC.AdapterLuid
            if (Devices.TryGetValue(luid, out var kept))
            {
                if (!recreate) { device = kept.Device; context = kept.Context; return true; }
                Release(kept.Context);
                Release(kept.Device);
                Devices.Remove(luid);
            }
            int hr = D3D11CreateDevice(adapter, 0 /* UNKNOWN : imposé avec un adaptateur */, IntPtr.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION, out device, out _, out context);
            if (hr < 0) { device = context = IntPtr.Zero; return false; }
            Devices[luid] = (device, context);
            return true;
        }

        static void Fail(string deviceName, string step, int hr)
        {
            Log.Error("Capture HDR (" + deviceName + ") : " + step + (hr != 0 ? " 0x" + hr.ToString("X8") : "") + ", capture classique conservée.");
        }

        // ---- Ramener l'image HDR en SDR ----

        // Seuil à partir duquel les hautes lumières sont adoucies (1 = blanc SDR de Windows).
        internal const float Knee = 0.75f;

        // Dernière conversion (diagnostic des tests uniquement).
        internal static string LastInfo;

        // Pixels scRGB (demi-flottants RGBA, linéaires, 1.0 = 80 nits) → BGRA 8 bits sRGB.
        // sdrWhite = blanc SDR réglé dans Windows, en unités scRGB (1.0 = 80 nits).
        // Si rien ne dépasse ce blanc, l'image est simplement convertie, sans compression.
        internal static void ToneMap(ushort* src, int srcStride, byte* dst, int dstStride, int width, int height, float sdrWhite)
        {
            float[] half = HalfTable.Value;
            float[] encode = SrgbTable.Value;
            float inv = 1f / Math.Max(sdrWhite, 0.01f);

            // 1) Pic de luminosité de l'écran, relatif au blanc SDR.
            float peak = 0f;
            object gate = new object();
            Parallel.For(0, height, () => 0f, (y, _, local) =>
            {
                ushort* p = (ushort*)((byte*)src + (long)y * srcStride);
                for (int x = 0; x < width; x++, p += 4)
                {
                    float m = Math.Max(half[p[0]], Math.Max(half[p[1]], half[p[2]]));
                    if (m > local) local = m; // NaN ignoré par la comparaison
                }
                return local;
            }, local => { lock (gate) if (local > peak) peak = local; });
            peak *= inv;
            if (float.IsInfinity(peak)) peak = 10000f / 80f * inv;
            LastInfo = "blanc SDR " + (sdrWhite * 80f).ToString("0") + " nits, pic x" + peak.ToString("0.00");

            // 2) Courbe : identique sous le seuil, puis Reinhard étendu qui amène le pic
            //    exactement au blanc, avec une pente continue au seuil. Appliquée au canal
            //    le plus fort et répercutée sur les trois : la teinte est conservée.
            bool compress = peak > 1f;
            float w = 1f - Knee;
            float bigU = compress ? (peak - Knee) / w : 1f;
            float invU2 = 1f / (bigU * bigU);

            Parallel.For(0, height, y =>
            {
                ushort* p = (ushort*)((byte*)src + (long)y * srcStride);
                byte* q = dst + (long)y * dstStride;
                for (int x = 0; x < width; x++, p += 4, q += 4)
                {
                    float r = Clean(half[p[0]] * inv), g = Clean(half[p[1]] * inv), b = Clean(half[p[2]] * inv);
                    if (compress)
                    {
                        float m = Math.Max(r, Math.Max(g, b));
                        if (m > Knee)
                        {
                            float u = (m - Knee) / w;
                            float mapped = Knee + w * (u * (1f + u * invU2) / (1f + u));
                            float s = mapped / m;
                            r *= s; g *= s; b *= s;
                        }
                    }
                    q[0] = Encode(encode, b);
                    q[1] = Encode(encode, g);
                    q[2] = Encode(encode, r);
                    q[3] = 255;
                }
            });
        }

        // Version managée pour les tests : pixels RGBA en demi-flottants → BGRA 8 bits.
        internal static byte[] ToneMapPixels(Half[] rgba, int width, int height, float sdrWhite)
        {
            var bits = new ushort[rgba.Length];
            for (int i = 0; i < rgba.Length; i++) bits[i] = BitConverter.HalfToUInt16Bits(rgba[i]);
            var result = new byte[width * height * 4];
            fixed (ushort* s = bits)
            fixed (byte* d = result)
                ToneMap(s, width * 8, d, width * 4, width, height, sdrWhite);
            return result;
        }

        // Valeurs négatives (couleurs hors sRGB) et NaN ramenées à 0.
        static float Clean(float v) => v > 0f ? v : 0f;

        static byte Encode(float[] table, float linear)
        {
            if (linear >= 1f) return 255;
            float v = table[(int)(linear * (SrgbSteps - 1) + 0.5f)];
            return (byte)(v * 255f + 0.5f);
        }

        const int SrgbSteps = 16384;

        static readonly Lazy<float[]> SrgbTable = new Lazy<float[]>(() =>
        {
            var t = new float[SrgbSteps];
            for (int i = 0; i < SrgbSteps; i++)
            {
                double l = i / (double)(SrgbSteps - 1);
                t[i] = (float)(l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055);
            }
            return t;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        static readonly Lazy<float[]> HalfTable = new Lazy<float[]>(() =>
        {
            var t = new float[65536];
            for (int i = 0; i < 65536; i++) t[i] = (float)BitConverter.UInt16BitsToHalf((ushort)i);
            return t;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        // ---- Blanc SDR réglé dans Windows (Paramètres > Affichage > HDR) ----

        // Renvoie le blanc SDR en unités scRGB (1.0 = 80 nits).
        static float SdrWhiteScale(string gdiDeviceName)
        {
            const float fallback = 200f / 80f;
            try
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0) return fallback;
                var paths = new PathInfo[pathCount];
                var modes = new ModeInfo[modeCount];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0) return fallback;
                for (int i = 0; i < pathCount; i++)
                {
                    var source = new SourceName();
                    source.Header.Type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                    source.Header.Size = (uint)sizeof(SourceName);
                    source.Header.AdapterId = paths[i].SourceAdapterId;
                    source.Header.Id = paths[i].SourceId;
                    if (DisplayConfigGetDeviceInfo(&source) != 0) continue;
                    string name = new string(source.Name).TrimEnd('\0');
                    if (!string.Equals(name, gdiDeviceName, StringComparison.OrdinalIgnoreCase)) continue;

                    var white = new SdrWhite();
                    white.Header.Type = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                    white.Header.Size = (uint)sizeof(SdrWhite);
                    white.Header.AdapterId = paths[i].TargetAdapterId;
                    white.Header.Id = paths[i].TargetId;
                    if (DisplayConfigGetDeviceInfo(&white) != 0 || white.Level == 0) return fallback;
                    return white.Level / 1000f; // 1000 = 80 nits = 1.0 en scRGB
                }
            }
            catch (Exception ex) { Log.Error("Capture HDR : blanc SDR illisible : " + ex.Message); }
            return fallback;
        }

        // ---- COM minimal (appels par la table virtuelle, sans dépendance) ----

        static IntPtr Vt(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

        static void Release(IntPtr obj)
        {
            if (obj != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(obj, 2))(obj);
        }

        static IntPtr QueryInterface(IntPtr obj, Guid iid)
        {
            IntPtr result;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(obj, 0))(obj, &iid, &result);
            return hr < 0 ? IntPtr.Zero : result;
        }

        static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        static readonly Guid IID_IDXGIOutput5 = new Guid("80a07424-ab52-42eb-833c-0c42fd282d98");
        static readonly Guid IID_IDXGIOutput6 = new Guid("068346e8-aaec-4b84-add7-137f513f77a1");
        static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        const uint DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 = 12;
        const uint DXGI_FORMAT_R16G16B16A16_FLOAT = 10;
        const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
        const uint D3D11_SDK_VERSION = 7;
        const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        const uint D3D11_USAGE_STAGING = 3;
        const uint D3D11_CPU_ACCESS_READ = 0x20000;
        const uint D3D11_MAP_READ = 1;
        const uint QDC_ONLY_ACTIVE_PATHS = 2;
        const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        const uint DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL = 11;

        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
            IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
            out IntPtr device, out int featureLevel, out IntPtr context);

        [DllImport("user32.dll")]
        static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

        [DllImport("user32.dll")]
        static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
            ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);

        [DllImport("user32.dll")]
        static extern int DisplayConfigGetDeviceInfo(void* packet);

        [StructLayout(LayoutKind.Sequential)]
        struct Luid { public uint Low; public int High; }

        // DISPLAYCONFIG_PATH_INFO (72 octets).
        [StructLayout(LayoutKind.Sequential)]
        struct PathInfo
        {
            public Luid SourceAdapterId;
            public uint SourceId, SourceModeIndex, SourceStatus;
            public Luid TargetAdapterId;
            public uint TargetId, TargetModeIndex, OutputTechnology, Rotation, Scaling,
                        RefreshNumerator, RefreshDenominator, ScanLineOrdering;
            public int TargetAvailable;
            public uint TargetStatus, Flags;
        }

        // DISPLAYCONFIG_MODE_INFO : contenu inutile ici, seule la taille compte.
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        struct ModeInfo { public uint InfoType; }

        [StructLayout(LayoutKind.Sequential)]
        struct InfoHeader { public uint Type, Size; public Luid AdapterId; public uint Id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SourceName { public InfoHeader Header; public fixed char Name[32]; }

        [StructLayout(LayoutKind.Sequential)]
        struct SdrWhite { public InfoHeader Header; public uint Level; }
    }
}
