using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using ZoneShot.Core;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

static class Program
{
    static void Require(bool ok,string message) { if(!ok)throw new Exception(message);Console.WriteLine("OK "+message); }
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--inspect-updater"))
        {
            foreach(var ctor in typeof(TestVelopackLocator).GetConstructors())
                Console.WriteLine(string.Join(", ",ctor.GetParameters().Select(p=>p.ParameterType.Name+" "+p.Name)));
            return;
        }
        if (args.Length >= 4 && args[0] == "--verify-update")
        {
            string feed=args[1], root=System.IO.Path.GetFullPath(args[2]), version=args[3];
            var packages=System.IO.Path.Combine(root,"packages");
            System.IO.Directory.CreateDirectory(packages);
            string manifest=System.IO.Path.Combine(root,"current","sq.version");
            string id=System.Xml.Linq.XDocument.Load(manifest).Descendants().First(e=>e.Name.LocalName=="id").Value;
            var locator=new TestVelopackLocator(id,version,packages,
                System.IO.Path.Combine(root,"current"),root,System.IO.Path.Combine(root,"Update.exe"),"win",null,null,
                System.IO.Path.Combine(root,"current","ZoneShot.exe"));
            var manager=feed.StartsWith("https://github.com/",StringComparison.OrdinalIgnoreCase)
                ? new UpdateManager(new GithubSource(feed,null,false),null,locator)
                : new UpdateManager(System.IO.Path.GetFullPath(feed),null,locator);
            var update=manager.CheckForUpdatesAsync().GetAwaiter().GetResult();
            Require(update!=null,"Nouvelle version détectée dans le flux local");
            manager.DownloadUpdatesAsync(update).GetAwaiter().GetResult();
            Require(manager.UpdatePendingRestart!=null,"Package téléchargé et prêt à installer");
            if(args.Contains("--apply")) manager.ApplyUpdatesAndRestart(update.TargetFullRelease,new[]{"--tray"});
            return;
        }
        Require(StartupService.LaunchCommand(@"C:\Program Files\ZoneShot\ZoneShot.exe")=="\"C:\\Program Files\\ZoneShot\\ZoneShot.exe\" --tray","Commande de démarrage avec chemin contenant des espaces");
        var square=new List<Point>();
        Point[] corners={new Point(20,20),new Point(180,25),new Point(175,180),new Point(18,175),new Point(20,20)};
        for(int s=0;s<4;s++)for(int i=0;i<30;i++)square.Add(corners[s]+i/30.0*(corners[s+1]-corners[s])+new Vector(Math.Sin(i),Math.Cos(i)));
        square.Add(square[0]);
        foreach(double angle in new[]{0.0,0.3,0.8})
        {
            var rotated=square.Select(p=>new Point(p.X*Math.Cos(angle)-p.Y*Math.Sin(angle),p.X*Math.Sin(angle)+p.Y*Math.Cos(angle))).ToList();
            var geometry=SmartPen.Create(rotated,true,out PenShape kind);
            Require(kind==PenShape.Rectangle && geometry is RectangleGeometry,"Rectangle reconnu et redressé, angle "+angle);
        }
        var circle=Enumerable.Range(0,181).Select(i=>new Point(100+75*Math.Cos(i*Math.PI/90),100+75*Math.Sin(i*Math.PI/90))).ToList();
        SmartPen.Create(circle,true,out var circleKind);Require(circleKind==PenShape.Ellipse,"Cercle conservé");
        SmartPen.Create(square,false,out var free);Require(free==PenShape.Freehand,"Tracé libre conservé");
        foreach(string ratio in FrameLayout.Formats.Where(r=>r!="Libre"))
        {
            var p=FrameLayout.Padding(900,520,64,8,ratio);var parts=ratio.Split(':');
            Require((900+16+p.Left+p.Right)*int.Parse(parts[1])==(520+16+p.Top+p.Bottom)*int.Parse(parts[0]),"Format exact "+ratio);
        }
        var styles=new List<AppearancePreset>();
        Require(AppearancePreset.Store(styles,new AppearancePreset{Name="Test"}),"Création de style");
        Require(AppearancePreset.Store(styles,new AppearancePreset{Name="test"}) && styles.Count==1,"Remplacement de style");
        Require(!AppearancePreset.Store(styles,new AppearancePreset{Name=" "}),"Nom vide refusé");
    }
}
