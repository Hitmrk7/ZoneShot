using System;
using Velopack;
using ZoneShot.Core;

namespace ZoneShot
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Avant WPF et avant le mutex : les hooks d'installation doivent pouvoir sortir.
            VelopackApp.Build()
                .SetAutoApplyOnStartup(false)
                .OnBeforeUninstallFastCallback(v => StartupService.RemoveForCurrentInstall())
                .Run();
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
    }
}
