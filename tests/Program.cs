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
            Require(update!=null,"Nouvelle version détectée dans le flux de mises à jour");
            manager.DownloadUpdatesAsync(update).GetAwaiter().GetResult();
            Require(manager.UpdatePendingRestart!=null,"Package téléchargé et prêt à installer");
            if(args.Contains("--apply")) manager.ApplyUpdatesAndRestart(update.TargetFullRelease,new[]{"--tray"});
            return;
        }
        Require(StartupService.LaunchCommand(@"C:\Program Files\ZoneShot\ZoneShot.exe")=="\"C:\\Program Files\\ZoneShot\\ZoneShot.exe\" --tray","Commande de démarrage avec chemin contenant des espaces");
        using(var shot=new System.Drawing.Bitmap(80,60,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using(var zones=ZoneDetector.Snapshot())
        using(var overlay=new OverlayForm(shot,new System.Drawing.Rectangle(0,0,80,60),IntPtr.Zero,zones,false))
        {
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var getStyle=typeof(System.Windows.Forms.Control).GetMethod("GetStyle",flags);
            Require(!(bool)getStyle.Invoke(overlay,new object[]{System.Windows.Forms.ControlStyles.Selectable}),"La sélection n'est pas sélectionnable au clic");
            Require((bool)getStyle.Invoke(overlay,new object[]{System.Windows.Forms.ControlStyles.UserMouse}),"Traitement souris sans activation native");
            var message=System.Windows.Forms.Message.Create(IntPtr.Zero,0x0021,IntPtr.Zero,IntPtr.Zero);
            object[] activationArgs={message};
            typeof(OverlayForm).GetMethod("WndProc",flags).Invoke(overlay,activationArgs);
            Require(((System.Windows.Forms.Message)activationArgs[0]).Result==new IntPtr(3),"Le clic est conservé sans activer la sélection");
            void MouseMessage(int code,int x,int y)
            {
                object[] messageArgs={System.Windows.Forms.Message.Create(overlay.Handle,code,IntPtr.Zero,new IntPtr((y<<16)|(x&0xffff)))};
                typeof(OverlayForm).GetMethod("WndProc",flags).Invoke(overlay,messageArgs);
            }
            IntPtr captureBefore=Native.GetCapture(), foregroundBefore=Native.GetForegroundWindow();
            MouseMessage(0x0201,10,10);
            Require(Native.GetCapture()==captureBefore,"Le clic ne s'approprie pas la souris");
            MouseMessage(0x0200,40,35);
            var selection=(System.Drawing.Rectangle)typeof(OverlayForm).GetField("selection",flags).GetValue(overlay);
            Require(selection.Width==31 && selection.Height==26,"Le glisser de sélection fonctionne sans focus");
            MouseMessage(0x0202,40,35);
            Require(overlay.Result!=null && overlay.Result.Width==31 && overlay.Result.Height==26,"Le relâchement découpe la zone via les messages Windows");
            Require(Native.GetCapture()==captureBefore,"Le relâchement préserve la capture souris existante");
            Require(Native.GetForegroundWindow()==foregroundBefore,"La sélection et sa fermeture préservent la fenêtre active");
            overlay.Result.Dispose();
        }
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
