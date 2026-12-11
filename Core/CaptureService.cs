using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;
using WinForms = System.Windows.Forms;

namespace ZoneShot.Core
{
    // Orchestration d'une capture : figer l'écran, ouvrir la sélection, enregistrer, copier.
    public sealed class CaptureService
    {
        // Levé sur un fil secondaire après chaque capture enregistrée (chemin du fichier, image).
        public event Action<string, BitmapSource> CaptureSaved;
        // Levé sur un fil secondaire après « Copier le texte d'une zone » (texte trouvé, "" si aucun, null si erreur).
        public event Action<string> TextCaptured;

        volatile bool busy;
        volatile OverlayForm overlay;

        public bool IsSelecting { get { return overlay != null; } }

        public CaptureService()
        {
            // Écrans HDR : prépare Direct3D en arrière-plan pour que la première capture ne tarde pas.
            ThreadPool.QueueUserWorkItem(_ => HdrCapture.Prewarm());
        }

        // À appeler sur le fil de l'interface.
        // textMode = true : on ne garde pas l'image, on copie le texte qu'elle contient (OCR).
        public void Start() { Start(false); }

        public void Start(bool textMode)
        {
            if (busy) return;
            busy = true;

            IntPtr previous = Native.GetForegroundWindow();

            // 1) On fige l'écran AVANT d'afficher quoi que ce soit.
            Rectangle virt = WinForms.SystemInformation.VirtualScreen;
            Bitmap shot;
            try
            {
                shot = new Bitmap(virt.Width, virt.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(shot))
                    g.CopyFromScreen(virt.Left, virt.Top, 0, 0, virt.Size, CopyPixelOperation.SourceCopy);
                // Écrans en HDR : GDI coupe les hautes lumières (image cramée). On relit ces écrans
                // en 16 bits et on les ramène en SDR ; sans HDR, rien ne change.
                HdrCapture.Apply(shot, virt);
            }
            catch (Exception ex)
            {
                Log.Error("Capture de l'écran impossible : " + ex.Message);
                busy = false;
                return;
            }

            // Relevé des fenêtres visibles, pour la détection automatique des zones au survol.
            ZoneDetector zones = ZoneDetector.Snapshot();
            zones.Prefetch(WinForms.Cursor.Position);

            // 2) L'écran de sélection tourne sur son propre fil, avec sa propre file de messages.
            //    Sur le fil principal, il se bloquait par-dessus LoL.
            var thread = new Thread(() =>
            {
                Bitmap crop = null;
                string ocrText = null;
                bool ocrFinished = false;
                try
                {
                    var form = new OverlayForm(shot, virt, previous, zones, textMode);
                    overlay = form;
                    WinForms.Application.Run(form);
                    crop = form.Result;
                    ocrText = form.OcrText;
                    ocrFinished = form.OcrFinished;
                }
                catch (Exception ex) { Log.Error("Écran de sélection : " + ex); }
                finally
                {
                    overlay = null;
                    zones.Dispose();
                    shot.Dispose();
                }

                if (crop != null && textMode)
                {
                    // Texte déjà lu et copié par l'écran de sélection (pendant l'effet de scan).
                    crop.Dispose();
                    if (ocrFinished) TextCaptured?.Invoke(ocrText);
                }
                else if (crop != null)
                {
                    try
                    {
                        BitmapSource image = ImageUtil.FromGdi(crop);
                        crop.Dispose();
                        string path = SaveNew(image);
                        ImageUtil.CopyToClipboard(image);
                        CaptureSaved?.Invoke(path, image);
                    }
                    catch (Exception ex) { Log.Error("Enregistrement de la capture impossible : " + ex.Message); }
                }
                busy = false;
            });
            thread.SetApartmentState(ApartmentState.STA); // nécessaire pour le presse-papiers
            thread.IsBackground = true;
            thread.Name = "ZoneShot sélection";
            thread.Start();
        }

        public void CancelSelection()
        {
            OverlayForm o = overlay;
            if (o == null) return;
            try { o.BeginInvoke((WinForms.MethodInvoker)o.Cancel); } catch { }
        }

        // ---- Dossier des captures ----

        public static string Folder
        {
            get
            {
                string chosen = Settings.Current.CaptureFolder;
                if (!string.IsNullOrEmpty(chosen) && !string.Equals(chosen, failedFolder, StringComparison.OrdinalIgnoreCase)) return chosen;
                return DefaultFolder();
            }
        }

        // Lire le dossier ne doit jamais écrire un fichier de test dans Images : cela
        // déclenchait Defender à chaque nouvel emplacement/version de l'exécutable.
        static string failedFolder;
        static string DefaultFolder() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneShot", "Captures");

        public static IEnumerable<string> GalleryFolders
        {
            get
            {
                string primary = Folder;
                yield return primary;
                string previous = string.IsNullOrEmpty(Settings.Current.CaptureFolder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ZoneShot")
                    : Settings.Current.CaptureFolder;
                if (!string.Equals(primary, previous, StringComparison.OrdinalIgnoreCase)) yield return previous;
            }
        }

        public static bool IsWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".zoneshot-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static string SaveNew(BitmapSource image, string suffix = "")
        {
            string folder = Folder;
            try { return SaveInFolder(image, suffix, folder); }
            catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException) &&
                !string.Equals(folder, DefaultFolder(), StringComparison.OrdinalIgnoreCase))
            {
                Log.Error("Dossier de capture indisponible, utilisation du dossier local : " + ex.Message);
                failedFolder = folder;
                return SaveInFolder(image, suffix, DefaultFolder());
            }
        }

        static string SaveInFolder(BitmapSource image, string suffix, string folder)
        {
            Directory.CreateDirectory(folder);
            string name = "ZoneShot_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + suffix;
            string path = Path.Combine(folder, name + ".png");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, name + "_" + i + ".png");
            ImageUtil.SavePng(image, path);
            return path;
        }
    }
}
