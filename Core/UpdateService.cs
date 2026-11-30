using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Velopack;
using Velopack.Sources;

namespace ZoneShot.Core
{
    public sealed class UpdateService : IDisposable
    {
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        readonly UpdateManager manager;
        readonly bool configured;
        VelopackAsset pending;
        public event Action Changed;
        public bool IsBusy { get; private set; }
        public bool IsReady => pending != null;
        public string Status { get; private set; }
        public bool CanCheck => manager?.IsInstalled == true && StartupService.IsInstalled && configured;

        public UpdateService()
        {
            string repo = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(m => m.Key == "ZoneShot.UpdateRepository")?.Value;
            configured = Uri.TryCreate(repo, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "github.com";
            if (configured) manager = new UpdateManager(new GithubSource(repo, null, false));
            if (CanCheck)
            {
                pending = manager.UpdatePendingRestart;
                Status = pending == null ? "Recherche automatique au lancement et toutes les 6 heures." : "Version " + pending.Version + " prête à installer.";
            }
            else Status = "Les mises à jour sont disponibles dans la version installée.";
        }

        void Publish(string status)
        {
            Status = status;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess()) Changed?.Invoke();
            else dispatcher.InvokeAsync(() => Changed?.Invoke());
        }

        public async Task CheckAsync()
        {
            if (IsBusy || !CanCheck || cancellation.IsCancellationRequested) return;
            if (IsReady) { Publish("Version " + pending.Version + " prête à installer."); return; }
            IsBusy = true;
            Publish("Recherche de mises à jour…");
            try
            {
                var update = await manager.CheckForUpdatesAsync();
                if (cancellation.IsCancellationRequested) return;
                if (update == null) { Publish("ZoneShot est à jour."); return; }
                await manager.DownloadUpdatesAsync(update,
                    percent => Publish("Téléchargement de la mise à jour : " + percent + " %"), cancellation.Token);
                pending = update.TargetFullRelease;
                Publish("Version " + pending.Version + " prête. Redémarre ZoneShot pour l’installer.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Error("Mise à jour : " + ex.Message);
                Publish("Vérification impossible. Réessaie lorsque la connexion est disponible.");
            }
            finally { IsBusy = false; Publish(Status); }
        }

        public void RestartToUpdate()
        {
            if (!IsReady || IsBusy) return;
            if (App.Capture?.IsSelecting == true || Application.Current.Windows.OfType<UI.EditorWindow>().Any())
            { Publish("Ferme l’atelier et termine la sélection avant de redémarrer."); return; }
            manager.ApplyUpdatesAndRestart(pending, new[] { "--tray" });
        }

        public void Dispose() { cancellation.Cancel(); }
    }
}
