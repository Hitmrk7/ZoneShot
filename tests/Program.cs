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
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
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
        if (args.Length >= 2 && args[0] == "--hdr-capture")
        {
            // Capture réelle du bureau : PNG GDI seul, puis GDI + conversion des écrans HDR.
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // comme le manifeste de ZoneShot (PerMonitorV2)
            var virt=System.Windows.Forms.SystemInformation.VirtualScreen;
            using var shot=new System.Drawing.Bitmap(virt.Width,virt.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using(var g=System.Drawing.Graphics.FromImage(shot))g.CopyFromScreen(virt.Left,virt.Top,0,0,virt.Size);
            shot.Save(System.IO.Path.Combine(args[1],"gdi.png"));
            HdrCapture.Prewarm();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            int n=HdrCapture.Apply(shot,virt);
            Console.WriteLine("Écrans HDR convertis : "+n+" en "+watch.ElapsedMilliseconds+" ms ("+virt+")");
            {var big=new Half[2560*1440*4];for(int i=0;i<big.Length;i++)big[i]=(Half)(i%7*0.5f);HdrCapture.ToneMapPixels(big,2560,1440,6f);watch.Restart();HdrCapture.ToneMapPixels(big,2560,1440,6f);Console.WriteLine("Conversion seule : "+watch.ElapsedMilliseconds+" ms");}
            watch.Restart();HdrCapture.Apply(shot,virt);Console.WriteLine("Seconde passe : "+watch.ElapsedMilliseconds+" ms, "+HdrCapture.LastInfo);
            shot.Save(System.IO.Path.Combine(args[1],"hdr.png"));
            return;
        }
        if (args.Contains("--mouse-lock-test")) { MouseLockTest(true); if(args.Contains("--free"))MouseLockTest(false); /* --free : sans jeu qui bloque la souris au premier plan */ return; }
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
        IntPtr gameWindow=new IntPtr(101), selectionWindow=new IntPtr(202), otherWindow=new IntPtr(303);
        IntPtr restoredWindow=IntPtr.Zero;
        bool Restore(IntPtr window) { restoredWindow=window; return true; }
        Require(OverlayForm.RestoreForeground(gameWindow,selectionWindow,()=>IntPtr.Zero,Restore)
            && restoredWindow==gameWindow,"Régression : retour au jeu quand Windows ne signale aucun premier plan");
        restoredWindow=IntPtr.Zero;
        Require(OverlayForm.RestoreForeground(gameWindow,selectionWindow,()=>selectionWindow,Restore)
            && restoredWindow==gameWindow,"Retour au jeu si la sélection est active");
        restoredWindow=IntPtr.Zero;
        Require(!OverlayForm.RestoreForeground(gameWindow,selectionWindow,()=>otherWindow,Restore)
            && restoredWindow==IntPtr.Zero,"Une application choisie par Alt+Tab conserve le premier plan");
        Require(!OverlayForm.RestoreForeground(gameWindow,selectionWindow,()=>gameWindow,Restore)
            && restoredWindow==IntPtr.Zero,"Un jeu déjà actif n'est pas réactivé inutilement");
        Require(!OverlayForm.RestoreForeground(IntPtr.Zero,selectionWindow,()=>IntPtr.Zero,Restore)
            && restoredWindow==IntPtr.Zero,"Aucune activation sans fenêtre d'origine");
        Require(!OverlayForm.RestoreForeground(gameWindow,selectionWindow,()=>IntPtr.Zero,_=>false),
            "Un refus de Windows est signalé sans forcer l'activation");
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
        HdrChecks();
        CursorTrackerChecks();
    }

    // Essai réel (bouge la souris et couvre l'écran ~2 s) : un faux jeu remet le curseur au
    // centre en boucle pendant que la vraie sélection reçoit des mouvements et un glisser.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MouseInput{public uint Type,Pad;public int Dx,Dy;public uint Data,Flags,Time;public IntPtr Extra;}
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint SendInput(uint n,MouseInput[] i,int size);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    static void Send(uint flags,int dx=0,int dy=0)
    {
        SendInput(1,new[]{new MouseInput{Type=0,Dx=dx,Dy=dy,Flags=flags}},System.Runtime.InteropServices.Marshal.SizeOf<MouseInput>());
        System.Threading.Thread.Sleep(20);
    }
    static void MouseLockTest(bool gameLocks)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        var startPos=System.Windows.Forms.Cursor.Position;
        IntPtr gameWindow=Native.GetForegroundWindow(); // fenêtre d'origine (le jeu s'il est au premier plan)
        var virt=System.Windows.Forms.SystemInformation.VirtualScreen;
        var primary=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        var center=new System.Drawing.Point(primary.X+primary.Width/2,primary.Y+primary.Height/2);
        var shot=new System.Drawing.Bitmap(virt.Width,virt.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using(var g=System.Drawing.Graphics.FromImage(shot))g.CopyFromScreen(virt.Left,virt.Top,0,0,virt.Size);
        bool stop=false;
        var game=new System.Threading.Thread(()=>{while(!stop){if(gameLocks)SetCursorPos(center.X,center.Y);System.Threading.Thread.Sleep(4);}}){IsBackground=true};
        game.Start();
        OverlayForm overlay=null;var shown=new System.Threading.ManualResetEventSlim();
        var ui=new System.Threading.Thread(()=>{
            using var zones=ZoneDetector.Snapshot();
            overlay=new OverlayForm(shot,virt,gameWindow,zones,false);
            overlay.Shown+=(s,e)=>shown.Set();
            System.Windows.Forms.Application.Run(overlay);
        });
        if(!gameLocks)SetCursorPos(center.X,center.Y);
        ui.SetApartmentState(System.Threading.ApartmentState.STA);ui.Start();
        System.Drawing.Bitmap result=null;bool virtualSeen=false;System.Drawing.Point virtualPos=default;
        try
        {
            shown.Wait(5000);
            // ZS_MOVER : exe externe qui envoie les mêmes mouvements depuis un autre processus,
            // comme la vraie souris (la sélection n'est alors pas l'auteur de la dernière entrée).
            string mover=Environment.GetEnvironmentVariable("ZS_MOVER");
            System.Diagnostics.Process moverProcess=null;
            if(mover!=null){moverProcess=System.Diagnostics.Process.Start(mover);System.Threading.Thread.Sleep(300+10*25+250);}
            else{System.Threading.Thread.Sleep(300);for(int i=0;i<10;i++)Send(1,-30,-20);System.Threading.Thread.Sleep(150);} // MOUSEEVENTF_MOVE (relatif)
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            virtualSeen=(bool)typeof(OverlayForm).GetField("virtualCursor",flags).GetValue(overlay);
            virtualPos=(System.Drawing.Point)typeof(OverlayForm).GetField("cursorScreen",flags).GetValue(overlay);
            if(moverProcess!=null)moverProcess.WaitForExit(5000);
            else{Send(2);for(int i=0;i<5;i++)Send(1,40,30);Send(4);} // appui, glisser, relâché
            if(!ui.Join(3000)){overlay.BeginInvoke((Action)overlay.Cancel);ui.Join(2000);}
            result=overlay.Result;
        }
        finally{stop=true;game.Join();SetCursorPos(startPos.X,startPos.Y);}
        Console.WriteLine("Curseur virtuel : "+virtualSeen+" en "+virtualPos+" (centre "+center+")");
        if(!gameLocks)
        {
            Require(!virtualSeen,"Souris réelle sans blocage : pas de curseur virtuel");
            Require(result!=null&&result.Width>=100&&result.Height>=75&&result.Width<shot.Width/2,"Souris réelle sans blocage : glisser normal ("+(result==null?"aucune":result.Width+"x"+result.Height)+")");
            return;
        }
        Require(virtualSeen,"Souris réelle : jeu qui bloque le curseur → curseur virtuel activé");
        Require(Math.Abs(virtualPos.X-center.X)>100&&Math.Abs(virtualPos.Y-center.Y)>60,"Souris réelle : le curseur virtuel s'est éloigné du centre");
        Require(result!=null,"Souris réelle : le glisser en curseur virtuel produit une capture");
        Console.WriteLine("Zone : "+result.Width+"x"+result.Height);
        Require(result.Width>=100&&result.Height>=75&&result.Width<shot.Width/2,"Souris réelle : taille de la zone cohérente avec le glisser");
    }

    // Curseur bloqué par un jeu pendant la sélection (Monster Hunter Wilds).
    static void CursorTrackerChecks()
    {
        var screens=new[]{new System.Drawing.Rectangle(0,0,2560,1440),new System.Drawing.Rectangle(2560,0,1920,1080)};
        System.Drawing.Point P(int x,int y)=>new System.Drawing.Point(x,y);

        // Bureau normal, souris à 1000 Hz : le curseur suit, aucun blocage.
        var t=new CursorTracker(P(100,100),screens);
        var cur=P(100,100);
        for(int i=0;i<2000;i++){var pt=P(100+(i*7)%2000,100+(i*3)%1200);t.Move(pt,cur,i);cur=pt;}
        Require(!t.Locked && t.Position==cur,"Souris : bureau normal, le curseur suit sans mode virtuel");

        // Pousser contre le bord droit de l'écran : pas un blocage.
        t=new CursorTracker(P(4479,500),screens);cur=P(4479,500);
        for(int i=0;i<200;i++)t.Move(P(4489,500),cur,i);
        Require(!t.Locked && t.Position.X==4479,"Souris : bord de l'écran, ni blocage ni sortie de l'écran");

        // Jeu qui remet le curseur au centre à chaque image (~7 ms) avec une souris à 1000 Hz :
        // entre deux remises, le curseur suit ; le blocage doit quand même être reconnu.
        var center=P(1280,720);
        t=new CursorTracker(center,screens);cur=center;
        int ms=0;
        for(;ms<200&&!t.Locked;ms++){var pt=P(cur.X+3,cur.Y+1);t.Move(pt,cur,ms);cur=(ms%7==6)?center:pt;}
        Require(t.Locked&&ms<100,"Souris : jeu qui recentre à chaque image → curseur virtuel en "+ms+" ms");
        var before=t.Position;
        for(int i=0;i<30;i++)t.Move(P(center.X+20,center.Y+4),center,ms+i);
        Require(t.Position==P(before.X+600,before.Y+120),"Souris : le curseur virtuel avance avec les vrais déplacements");
        for(int i=0;i<500;i++)t.Move(P(center.X-50,center.Y),center,ms+100+i);
        Require(t.Position.X==0,"Souris : curseur virtuel retenu au bord du bureau");

        // Quelques déplacements isolés du curseur par une autre appli (espacés) : rien.
        t=new CursorTracker(P(500,500),screens);cur=P(500,500);
        for(int i=0;i<5000;i++){var pt=P(500+i%3,500);t.Move(pt,cur,i);cur=(i%400==399)?P(900,900):pt;}
        Require(!t.Locked,"Souris : des déplacements isolés du curseur ne passent pas en mode virtuel");
    }

    // Conversion HDR (scRGB linéaire, 1.0 = 80 nits) vers SDR 8 bits.
    static void HdrChecks()
    {
        const float white=2.5f; // blanc SDR à 200 nits
        byte[] Map(params float[][] px)
        {
            var data=new Half[px.Length*4];
            for(int i=0;i<px.Length;i++){for(int c=0;c<3;c++)data[i*4+c]=(Half)(px[i][c]*white);data[i*4+3]=(Half)1f;}
            return HdrCapture.ToneMapPixels(data,px.Length,1,white);
        }
        double Linear(byte b){double v=b/255.0;return v<=0.04045?v/12.92:Math.Pow((v+0.055)/1.055,2.4);}

        var sdr=Map(new[]{0.2140f,0.2140f,0.2140f},new[]{1f,1f,1f},new[]{0f,0f,0f},new[]{1f,0f,0f});
        Require(sdr[0]==128&&sdr[1]==128&&sdr[2]==128,"HDR : gris SDR rendu comme en sRGB classique (128)");
        Require(sdr[4]==255&&sdr[8]==0&&sdr[14]==255&&sdr[12]==0,"HDR : blanc, noir et rouge SDR intacts sans haute lumière");
        Require(sdr[3]==255&&sdr[7]==255,"HDR : pixels opaques");

        var hdr=Map(new[]{0.2140f,0.2140f,0.2140f},new[]{1.5f,1.5f,1.5f},new[]{3f,3f,3f},new[]{5f,5f,5f},new[]{4f,2f,1f});
        Require(hdr[0]==128,"HDR : tons moyens conservés malgré des hautes lumières");
        Require(hdr[12]==255,"HDR : le pic devient le blanc");
        Require(hdr[4]<hdr[8]&&hdr[8]<hdr[12]&&hdr[4]>200,"HDR : hautes lumières adoucies et ordonnées, pas coupées ("+hdr[4]+", "+hdr[8]+")");
        double r=Linear(hdr[18]),g=Linear(hdr[17]),b=Linear(hdr[16]);
        Require(Math.Abs(r/g-2)<0.08&&Math.Abs(g/b-2)<0.12,"HDR : teinte conservée lors de la compression ("+hdr[18]+","+hdr[17]+","+hdr[16]+")");

        var odd=Map(new[]{-0.5f,float.NaN,0.5f});
        Require(odd[2]==0&&odd[1]==0&&odd[0]>0,"HDR : valeurs négatives et NaN ramenées à 0");
    }
}
