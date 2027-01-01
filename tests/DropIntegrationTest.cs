using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Exercise the WPF OleDropTarget of our own invisible test window.
// No keyboard, clipboard, mouse, desktop change or application entry point.
internal static class DropIntegrationTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr h, string prop);

    static object target;
    static Type contract;
    static FrameworkElement island;
    static Type type;
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Copy = 1, Move = 2;

    static int Call(string name, params object[] args)
    {
        return CallOn(target, name, args);
    }
    static int CallOn(object recipient, string name, params object[] args)
    {
        int hr = (int)contract.GetMethod("Ole" + name).Invoke(recipient, args);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        return args.Length == 0 ? 0 : (int)args[args.Length - 1];
    }

    static void Set(string field, object value) { type.GetField(field, Members).SetValue(island, value); }
    static object Get(string field) { return type.GetField(field, Members).GetValue(island); }
    static IList Items {
        get {
            object shelf = Get("shelf");
            return (IList)shelf.GetType().GetField("Items", Members).GetValue(shelf);
        }
    }
    static object ItemValue(int i, string field)
    {
        var item = Items[i];
        var member = item.GetType().GetField(field, Members);
        return member != null ? member.GetValue(item) : item.GetType().GetProperty(field, Members).GetValue(item, null);
    }

    static string modeName;
    static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(modeName + " " + description);
        if (modeName!=null) return;
        Console.WriteLine("PASS " + description);
    }

    static void Flush()
    {
        island.InvalidateVisual();
        island.UpdateLayout();
        island.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => {}));
    }

    static long PointAt(int x, int y)
    {
        Point p = island.PointToScreen(new Point(x, y));
        return ((long)(int)p.Y << 32) | (uint)(int)p.X;
    }

    static object Invoke(string name, params object[] args)
    {
        return type.GetMethod(name, Members).Invoke(island, args);
    }

    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr hwnd, int index);
    static bool Transparent() {
        return (GetWindowLong((IntPtr)Get("overlay"), -20) & 0x20) != 0;
    }

    static void Mode(bool notch, double zoom, string path)
    {
        var win = (Window)Get("win");
        Set("dropEnabled", true);
        Set("passClicks", false);
        Set("hideIdle", true);
        Set("notch", notch);
        Set("dock", notch ? 1.0 : 0.0);
        Set("zoom", zoom);
        island.LayoutTransform = new ScaleTransform(zoom, zoom);
        win.Width=380*zoom;
        win.Height=210*zoom;
        Invoke("ConfigureDrop");
        Set("dropArmed", false);
        for (int i=0;i<80;i++) Invoke("Motion",.032);
        Invoke("UpdateMouseAccess");
        Flush();
        var data = new System.Windows.Forms.DataObject();
        data.SetData(DataFormats.FileDrop, false, new[] {path});
        long top = PointAt(190, 0);
        string mode = (notch ? "Notch" : "Pill") + " " + zoom + "x";
        modeName = mode;
        Check((int)(top >> 32)==0, "top pixel y=0");
        Check(Items.Count == 0 && !(bool)Get("dropOpen") && Transparent(),"hidden idle window passes clicks");
        Set("dropArmed", true);
        Invoke("UpdateMouseAccess");
        Flush();
        Check(!Transparent(), "armed zone accepts mouse input");
        int effect = Call("DragEnter", data, 1, top, Copy|Move);
        Check(effect == Copy && (bool)Get("dropReceiving"), "DragEnter");
        for (int i=0;i<20;i++) Invoke("Motion",.032);
        Flush();
        Check(Call("DragOver", 1, top, Copy|Move) == Copy && (bool)Get("dropReceiving"), "top pixel DragOver after expanding");
        Check(Call("DragOver", 1, PointAt(345, 150), Copy|Move) == Copy && (bool)Get("dropReceiving"), "target remains active at bottom edge");
        Check(Call("Drop", data, 0, top, Copy|Move) == Copy && Items.Count==1 && (bool)Get("dropOpen"), "top pixel Drop");
        for (int i=0;i<50;i++) Invoke("Motion", .032);
        Flush();
        Set("passClicks", true);
        Invoke("ConfigureDrop");
        Invoke("UpdateMouseAccess");
        Flush();
        Check(!island.AllowDrop && !(bool)Get("dropOpen") && Transparent() && Items.Count==1, "click-through disables incoming drops and preserves shelf");
        Check(Call("DragEnter", data, 1, top, Copy|Move)==0 && !(bool)Get("dropReceiving"),"click-through refuses DragEnter");
        Call("DragLeave");
        Set("passClicks", false);
        Invoke("ConfigureDrop");
        Invoke("UpdateMouseAccess");
        Check(island.AllowDrop && !Transparent() && Items.Count==1, "restoring input restores nonempty shelf");
        Set("dropEnabled", false);
        Invoke("ConfigureDrop");
        Check(!island.AllowDrop && Items.Count==0, "disable clears references");
        Check(Call("DragEnter", data, 1, top, Copy|Move)==0 && !(bool)Get("dropReceiving"),"disable refuses DragEnter");
        Call("DragLeave");
    }

    static void Modes(string path)
    {
        foreach (bool notch in new[] {false, true})
            for(int z=75;z<=140;z++)
                Mode(notch, z / 100.0, path);
        modeName=null;
        Console.WriteLine("PASS Pill + Notch, all 132 combinations x75..140%, y=0, empty shelf, enter/over/drop, pass-through, re-enable and disabling");
        Set("dropEnabled", true);
        Set("notch", false);
        Set("zoom", 1.0);
        Set("dock", 0.0);
        island.LayoutTransform = Transform.Identity;
        var win = (Window)Get("win");
        win.Width=380;
        win.Height=210;
        Invoke("ConfigureDrop");
        Set("dropArmed", true);
        Invoke("UpdateMouseAccess");
        for(int i=0;i<50;i++) Invoke("Motion",.032);
        Flush();
    }
    static void Test(string picture, string document)
    {
        int entries = 0, moves = 0, leaves = 0, drops = 0;
        island.AddHandler(DragDrop.DragEnterEvent, new DragEventHandler((s,e) => entries++), true);
        island.AddHandler(DragDrop.DragOverEvent, new DragEventHandler((s,e) => moves++), true);
        island.AddHandler(DragDrop.DragLeaveEvent, new DragEventHandler((s,e) => leaves++), true);
        island.AddHandler(DragDrop.DropEvent, new DragEventHandler((s,e) => drops++), true);
        Check(island.AllowDrop, "ConfigureDrop enables WPF file drops");
        Check(Items.Count == 0 && !(bool)Get("dropOpen"), "initially empty");

        // Use a Forms data object, crossing into WPF via the COM IDataObject interface.
        var data = new System.Windows.Forms.DataObject();
        data.SetData(DataFormats.FileDrop, false, new [] { picture, document, picture });
        var text = new DataObject(DataFormats.UnicodeText, "ignore this text");
        int effects = Copy | Move;
        long start = PointAt(190, 22), over = PointAt(195, 23);
        Check(Call("DragEnter", text, 1, start, effects) == 0 && !(bool)Get("dropReceiving"), "reject text");
        Call("DragLeave");
        Check(Call("DragEnter", data, 1, start, Move) == 0 && !(bool)Get("dropReceiving"), "reject move-only source");
        Call("DragLeave");

        Check(Call("DragEnter", data, 1, start, effects) == Copy && (bool)Get("dropReceiving"), "file DragEnter advertises Copy");
        Check(Call("DragOver", 1, over, effects) == Copy && (bool)Get("dropReceiving"), "DragOver inside armed area");
        Call("DragLeave");
        Check(!(bool)Get("dropReceiving") && Items.Count == 0 && !(bool)Get("dropOpen"), "DragLeave cancels pending drop and leaves shelf empty");

        Set("dropArmed", true);
        Flush();
        Check(Call("DragEnter", data, 1, start, effects) == Copy, "can re-enter after cancellation");
        Check(Call("DragOver", 1, over, effects) == Copy, "pointer remains a copy operation");
        Check(Call("Drop", data, 0, over, effects) == Copy, "Drop accepts FileDrop as Copy");
        Check(!(bool)Get("dropReceiving") && (bool)Get("dropOpen"), "opens shelf and exits receiving state");
        Check(Items.Count == 2 && (string)ItemValue(0, "Path") == picture && (string)ItemValue(1, "Path") == document,
              "two unique paths in source order");
        Check(entries >= 2 && moves >= 2 && leaves >= 1 && drops == 1, "real WPF Enter / Over / Leave / Drop routed events observed");

        DateTime until = DateTime.UtcNow.AddSeconds(5);
        do {
            Flush();
            if (ItemValue(0, "Preview") != null) break;
            System.Threading.Thread.Sleep(20);
        } while (DateTime.UtcNow < until);
        var preview = ItemValue(0, "Preview") as BitmapSource;
        Check(preview != null && preview.IsFrozen && preview.PixelWidth > 0 && preview.PixelHeight > 0,
              "asynchronous PNG preview delivered to item");
        Console.WriteLine("Preview {0}x{1}", preview.PixelWidth, preview.PixelHeight);
        Check(File.Exists(picture) && File.Exists(document), "original files remain");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr hDrop, uint file, System.Text.StringBuilder name, uint length);

    [DllImport("ole32.dll")]
    static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM storage);

    // Also verify a native file consumer can request and decode the CF_HDROP.
    static void CheckNativeDrop(IDataObject data) {
        var native = (System.Runtime.InteropServices.ComTypes.IDataObject)data;
        var format = new System.Runtime.InteropServices.ComTypes.FORMATETC {
            cfFormat = 15, // CF_HDROP
            tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL,
            dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1
        };
        if(native.QueryGetData(ref format)!=0) throw new InvalidOperationException("missing native CF_HDROP");
        var managed=(string[])data.GetData(DataFormats.FileDrop, false);
        System.Runtime.InteropServices.ComTypes.STGMEDIUM storage;
        native.GetData(ref format, out storage);
        try {
            var h=storage.unionmember;
            if(storage.tymed!=format.tymed || DragQueryFile(h, UInt32.MaxValue, null, 0)!=managed.Length)
                throw new InvalidOperationException("native CF_HDROP count mismatch");
            for(uint i=0; i<managed.Length; ++i) {
                var path = new System.Text.StringBuilder(32768);
                DragQueryFile(h, i, path, (uint)path.Capacity);
                if(path.ToString()!=managed[i]) throw new InvalidOperationException("native CF_HDROP path mismatch");
            }
        } finally { ReleaseStgMedium(ref storage); }
    }

    static void Outbound(string picture, string document)
    {
        var receiver = new System.Windows.Controls.Border { AllowDrop = true, Background = Brushes.Black };
        var win = new Window {
            Title = "Island test receiver", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, Width = 120, Height = 120, ShowInTaskbar = false, ShowActivated = false,
            Left = -7000, Top = -5000, Opacity = 0, Content = receiver
        };
        try {
            win.Show();
            var hwnd = new WindowInteropHelper(win).Handle;
            Flush();
            var sink = Marshal.GetObjectForIUnknown(GetProp(hwnd, "OleDropTargetInterface"));
            var p = receiver.PointToScreen(new Point(20,20));
            long xy = ((long)(int)p.Y << 32) | (uint)(int)p.X;
            int entered=0, over=0, left=0, dropped=0;
            string[] received = null;
            bool accepting = true, cancel = false;
            DragEventHandler receive = (s, e) => {
                if (e.RoutedEvent == DragDrop.DragEnterEvent) entered++;
                if (e.RoutedEvent == DragDrop.DragOverEvent) over++;
                if (e.RoutedEvent == DragDrop.DragLeaveEvent) {left++; return;}
                if (e.AllowedEffects != DragDropEffects.Copy || !e.Data.GetDataPresent(DataFormats.FileDrop, false))
                    throw new InvalidOperationException("recipient did not see Copy | FileDrop");
                e.Handled = true;
                e.Effects = accepting ? DragDropEffects.Copy : DragDropEffects.None;
                if (e.RoutedEvent == DragDrop.DropEvent) {
                    dropped++;
                    if (accepting) received = (string[])e.Data.GetData(DataFormats.FileDrop, false);
                }
            };
            receiver.DragEnter+=receive;
            receiver.DragOver+=receive;
            receiver.DragLeave+=receive;
            receiver.Drop+=receive;
            Func<IDataObject,DragDropEffects,DragDropEffects> transfer=(data,effects)=>{
                if (!(bool)Get("sending") || effects!=DragDropEffects.Copy || !data.GetDataPresent(DataFormats.FileDrop, false))
                    throw new InvalidOperationException("incorrect outbound operation state");
                CheckNativeDrop(data);
                received=null;
                int requested=accepting?Copy:0;
                if(CallOn(sink, "DragEnter",data,1,xy,(int)effects)!=requested || CallOn(sink,"DragOver",1,xy,(int)effects)!=requested)
                    throw new InvalidOperationException("recipient effect not observed");
                if(cancel || !accepting) {
                    CallOn(sink,"DragLeave");
                    return DragDropEffects.None;
                }
                return (DragDropEffects)CallOn(sink,"Drop",data,0,xy,(int)effects);
            };
            Console.WriteLine("--- outbound");
            object first=Items[0], last=Items[1];
            cancel=true;
            Invoke("SendDrop",null,transfer);
            Check(Items.Count==2 && Items[0]==first && Items[1]==last && (bool)Get("dropOpen") && !(bool)Get("sending") &&
                left==1 && dropped==0 && received==null, "cancelled transfer retains both files");
            cancel=false; accepting=false;
            Invoke("SendDrop", first, transfer);
            Check(Items.Count==2 && (bool)Get("dropOpen") && !(bool)Get("sending") && left==2 && dropped==0 && received==null, "declining recipient leaves both files");
            accepting=true;
            Func<IDataObject,DragDropEffects,DragDropEffects> badResult = (d,e) => DragDropEffects.Move;
            Invoke("SendDrop", first, badResult);
            Check(Items.Count==2 && (bool)Get("dropOpen") && !(bool)Get("sending"), "unexpected Move result leaves files untouched");
            Func<IDataObject,DragDropEffects,DragDropEffects> fail = (d,e) => {throw new COMException("synthetic cancellation");};
            Invoke("SendDrop", first, fail);
            Check(Items.Count==2 && (bool)Get("dropOpen") && !(bool)Get("sending"), "COM failure restores shelf");
            Func<IDataObject,DragDropEffects,DragDropEffects> self = (d,e) => {
                Set("dropArmed",true);
                Flush();
                var at=PointAt(190,15);
                int result=Call("DragEnter",d,1,at,(int)e);
                Call("DragLeave");
                return (DragDropEffects)result;
            };
            Invoke("SendDrop", null, self);
            Check(Items.Count==2 && !(bool)Get("dropReceiving") && !(bool)Get("sending"), "rejects own file drag");
            Invoke("SendDrop", first, transfer);
            Check(received!=null && received.Length==1 && received[0]==picture && dropped==1 && Items.Count==1 &&
                  Items[0]==last && (bool)Get("dropOpen") && !(bool)Get("sending"), "second WPF window receives only selected image, unselected document stays");

            Set("dropArmed",true); Flush();
            long spot=PointAt(190,23);
            var refill = new DataObject(DataFormats.FileDrop, new [] {picture});
            Check(Call("DragEnter", refill, 1, spot, Copy)==Copy && Call("Drop",refill,0,spot,Copy)==Copy && Items.Count==2,"append another file via OLE");
            Invoke("SendDrop", null, transfer);
            Console.WriteLine("PASS native file payload decoded by Windows Shell DragQueryFileW");
            Check(received!=null && received.Length==2 && received[0]==picture && received[1]==document && dropped==2 && entered==4 && over==4 && Items.Count==0 &&
                  !(bool)Get("dropOpen") && !(bool)Get("sending"), "whole stack received in order; successful Copy clears shelf and closes it");
        } finally {win.Close();}
    }
    static void Settle()
    {
        for (int i = 0; i < 60; i++) Invoke("Motion", .032);
        Flush();
    }

    // Rasterise the actual OnRender output in local DIPs, independently of
    // window opacity and the monitor DPI. Test WPF's scaled hit path separately.
    static int[] CompactPixels()
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen()) d.DrawDrawing(VisualTreeHelper.GetDrawing(island));
        var bitmap = new RenderTargetBitmap(380, 54, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new int[380 * 54];
        bitmap.CopyPixels(pixels, 380 * 4, 0);
        return pixels;
    }

    static bool FilePress(Point local)
    {
        try { return (bool)Invoke("DropPress", local); }
        finally { Invoke("CancelPress"); }
    }

    static void CompactFiles()
    {
        var win = (Window)Get("win");
        Set("dropArmed", false);
        Set("playing", true);
        Set("activity", 1.0);
        var itemType = Items.GetType().GetGenericArguments()[0];
        foreach (double zoom in new[] { .75, 1.4, 1.0 })
        foreach (bool notch in new[] { true, false })
        foreach (int count in new[] { 6, 24 })
        {
            modeName = (notch ? "Notch" : "Pill") + " " + zoom + "x, " + count + " files";
            Set("notch", notch);
            Set("dock", notch ? 1.0 : 0.0);
            Set("zoom", zoom);
            island.LayoutTransform = new ScaleTransform(zoom, zoom);
            win.Width = 380 * zoom;
            win.Height = 210 * zoom;
            for (int i = 0; i < count; i++)
            {
                var item = Activator.CreateInstance(itemType);
                itemType.GetField("Name").SetValue(item, "Example-" + i + ".pdf");
                Items.Add(item);
            }
            Settle();
            var files = (Rect)Get("sideFileBounds");
            double shift = (double)Get("compactShift");
            Check(files.Width > 0 && files.Height > 0 && files.Right <= 380, "visible file area");
            var center = new Point(files.X + files.Width / 2, files.Y + files.Height / 2);
            var player = new Point(190 + shift, notch ? 18.5 : 28.5);
            Check(win.InputHitTest(island.TranslatePoint(player, win)) == island && !FilePress(player), "player retains clicks");
            Check(win.InputHitTest(island.TranslatePoint(center, win)) == island && FilePress(center), "files receive clicks");
            int[] pixels = CompactPixels();
            if (notch)
            {
                Check(shift < 0 && files.Top >= 0 && files.Bottom <= 37, "file area stays inside notch");
                for (int y = 0; y <= 32; y++)
                    for (int x = (int)player.X; x <= (int)center.X; x++)
                        Check(((uint)pixels[380 * y + x] >> 24) >= 245, "opaque bridge from player to files");
                for (int x = (int)files.Left; x < (int)files.Right; x++)
                    Check(pixels[380 * 39 + x] == 0, "no file badge protrudes below notch");
            }
            else
            {
                bool gap = false;
                for (int x = (int)player.X; x < (int)center.X; x++)
                    gap |= pixels[380 * (int)player.Y + x] == 0;
                Check(shift == 0 && gap && pixels[380 * (int)center.Y + (int)center.X] != 0, "separate floating file bubble");
            }

            Set("codeMessage", "Done");
            Settle();
            Check(((Rect)Get("sideFileBounds")).Width <= 0 && !FilePress(center) && Items.Count == count,
                "Codex notification hides file target without losing files");
            Set("codeMessage", null);
            Settle();
            Check(FilePress(center), "files return after notification");
            Invoke("RemoveDrop", (object)null);
            Settle();
            Check(Items.Count == 0 && ((Rect)Get("sideFileBounds")).Width <= 0 &&
                (double)Get("compactShift") == 0 && !FilePress(center), "clear removes file target and recenters player");
        }
        Set("playing", false);
        Settle();
        modeName = null;
        Console.WriteLine("PASS compact music + 6/24 files, Notch and Pill at 75/100/140%, WPF rendering, hits, notice and clear");
    }

    static void PairedNotch()
    {
        Set("notch", true);
        Set("dock", 1.0);
        var watchType = type.GetNestedType("Watch", BindingFlags.NonPublic);
        var timer = Activator.CreateInstance(watchType);
        watchType.GetField("pause").SetValue(timer, true);
        watchType.GetField("left").SetValue(timer, 58);
        watchType.GetField("total").SetValue(timer, 120);
        foreach (string mode in new[] { "two watches", "watch + local timer", "watch + music", "agent + music", "watch + agent" })
        {
            modeName = mode;
            Set("watch", mode == "agent + music" ? null : timer);
            Set("second", mode == "two watches" ? timer : null);
            Set("running", mode == "watch + local timer");
            Set("playing", mode.EndsWith("music"));
            Set("runningAgent", mode.Contains("agent") ? "Test" : null);
            Set("codeStart", mode.Contains("agent") ? DateTime.UtcNow : DateTime.MinValue);
            Settle();
            var pixels = CompactPixels();
            double boundary = (double)Get("secondaryStart") + (double)Get("compactShift");
            Check(boundary > 190 && boundary < 310, "secondary action has a separate target");
            int end = (int)boundary + 32;
            for (int y = 0; y < 30; y++)
                for (int x = 190; x <= end; x++)
                    Check(((uint)pixels[380 * y + x] >> 24) >= 245, "joined secondary activity");
            Check(!FilePress(new Point(boundary + 22, 18)), "secondary activity is not a file target");
        }
        modeName = null;
        Set("watch", null);
        Set("runningAgent", null);
        Set("codeStart", DateTime.MinValue);
        Set("notch", false);
        Settle();
        Console.WriteLine("PASS paired Notch: two timers, music, agent and watch combinations");
    }

    static void Settings(string folder)
    {
        string config = Path.Combine(folder, "test-mode");
        Set("config", config);
        Set("win", new Window());
        Set("overlay", IntPtr.Zero);
        File.WriteAllLines(config + ".prefs", new[] { "105", "110", "1", "0", "1", "1", "1", "", "1", "0", "0" });
        Invoke("ReadOptions");
        Check((bool)Get("dropEnabled") && (double)Get("zoom") == 1.05, "legacy settings retained");
        using (var menu = new System.Windows.Forms.ToolStripMenuItem())
        {
            Set("statusItem", menu);
            Invoke("CreatePanel");
            var panel = (Window)Get("prefs");
            panel.WindowStartupLocation = WindowStartupLocation.Manual;
            panel.Left = panel.Top = -5000;
            panel.Opacity = 0;
            panel.ShowInTaskbar = panel.ShowActivated = false;
            panel.Show();
            try
            {
                Action<string> click = id => ((ButtonBase)panel.FindName(id)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                foreach (string id in new[] { "Page1", "Page2", "Page0" }) { click(id); panel.UpdateLayout(); }
                Check(((StackPanel)panel.FindName("Looks")).IsVisible, "settings navigation");
                foreach (string shape in new[] { "Cut", "Pill" })
                {
                    click(shape);
                    Check((bool)Get("notch") == (shape == "Cut"), "select " + shape);
                    for (int i = 0; i < 5; i++)
                    {
                        click("Demo" + i);
                        Check((int)Get("sampleId") == i, "preview " + i);
                        click("Replay");
                        panel.UpdateLayout();
                        Flush();
                    }
                }
                ((Slider)panel.FindName("Zoom")).Value = 140;
                ((Slider)panel.FindName("Tempo")).Value = 50;
                var toggle = (CheckBox)panel.FindName("DropEnabled");
                toggle.IsChecked = false; click("DropEnabled");
                Invoke("ReadOptions");
                Check(!(bool)Get("dropEnabled") && !island.AllowDrop && (double)Get("zoom") == 1.4 &&
                    (double)Get("tempo") == .5, "save and restore Drop Island, zoom and speed");
                click("Defaults");
                Check(island.AllowDrop && (double)Get("zoom") == 1 && (double)Get("tempo") == 1, "reset settings");
            }
            finally { panel.Close(); }
            Check(Get("prefs") == null && Get("sample") == null, "settings and preview closed");
        }
    }

    [STAThread] static int Main(string[] args)
    {
        try {
            var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));

            var app = new Application();
            type = assembly.GetType("Island", true);
            island = (FrameworkElement)Activator.CreateInstance(type, true);
            var win = new Window {
                Title = "Island OLE test", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, Width = 380, Height = 210, ShowInTaskbar = false, ShowActivated = false,
                Left = -5000, Top = 0, Opacity = 0, Content = island
            };
            try {
                Set("win", win);

                var configure = type.GetMethod("ConfigureDrop", Members);
                if (configure == null) throw new InvalidOperationException("Build Island with Drop Island before running the test.");
                configure.Invoke(island, null);
                win.Show();
                var hwnd = new WindowInteropHelper(win).Handle;
                Set("overlay", hwnd);
                Set("dropArmed", true);
                Flush();
                var p = GetProp(hwnd, "OleDropTargetInterface");
                Check(p != IntPtr.Zero, "WPF registered an OLE target");
                target = Marshal.GetObjectForIUnknown(p);
                contract = target.GetType().GetInterface("IOleDropTarget");
                Modes(Path.GetFullPath(args[2]));
                Test(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                Outbound(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                CompactFiles();
                PairedNotch();
                Settings(Path.GetDirectoryName(Path.GetFullPath(args[1])));
            } finally { win.Close(); }
            GC.KeepAlive(app);
            return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
    }
}
