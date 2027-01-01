using System.Windows.Controls;
using System.Windows.Automation;
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Media.Control;
using Forms = System.Windows.Forms;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
[assembly: System.Reflection.AssemblyTitle("Island")]
[assembly: System.Reflection.AssemblyDescription("Music, timers and widgets for Windows")]
[assembly: System.Reflection.AssemblyCompany("cxcb-rep")]
[assembly: System.Reflection.AssemblyProduct("Island")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.0.0")]

partial class Island : FrameworkElement
{
    Window win;
    Forms.NotifyIcon tray;
    Manager manager;
    bool notch, timerMode;
    double activity, duration, position;
    bool paused;
    double waveLevel;
    static readonly OutputSpectrum spectrum = new OutputSpectrum();
    readonly double[] bars = new double[6];

    void UpdateAudio()
    {
        if (win != null)
            spectrum.Enable(mediaOn && ((playing && win.IsVisible) || (sample != null && sample.playing)));
    }
    Brush accent = B("E1ACFE");
    string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslandDesktop", "mode");
    bool busy, playing, open, running, alarm;
    string title = "", artist = "", key = "", error = "";
    BitmapSource art;
    double syncedAt;
    double progress, expand, vel, activityV, dock, dockV, hover, hoverV, change = 1, press = 1;
    BitmapSource previous;
    int pressed;
    bool animating;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    double stamp; TimeSpan lastFrame;
    static double Clamp(double x) { return Math.Max(0, Math.Min(1, x)); }
    static void Spring(ref double x, ref double v, double target, double dt, double k, double damping)
    {
        while (dt > 0)
        {
            double step = Math.Min(dt, .005); dt -= step;
            v += ((target - x) * k - v * damping) * step; x += v * step;
        }
        if (Math.Abs(target - x) < .0008 && Math.Abs(v) < .018) { x = target; v = 0; }
    }
    void Animate()
    {
        if (animating) return;
        stamp = clock.Elapsed.TotalSeconds; lastFrame = TimeSpan.MinValue;
        CompositionTarget.Rendering += Frame; animating = true;
    }
    void Frame(object sender, EventArgs args)
    {
        double now = clock.Elapsed.TotalSeconds;
        var rt = ((RenderingEventArgs)args).RenderingTime;
        if (rt == lastFrame) return;
        double delta = lastFrame == TimeSpan.MinValue ? now - stamp : (rt - lastFrame).TotalSeconds;
        lastFrame = rt;
        bool moving = Motion(Math.Max(.001, Math.Min(.033, delta)) * tempo); stamp = now;
        if (!moving) { CompositionTarget.Rendering -= Frame; animating = false; }
    }
    bool HasTrack { get { return playing || (paused && (!string.IsNullOrWhiteSpace(title) || art != null)); } }
    bool EmptyPlayer { get { return !HasTrack && !timerMode && !ShowWatch && !alarm && !Notifying && !CodeDone; } }
    double Active { get { return Notifying || watch != null || running || seconds != selected || HasTrack ? 1 : 0; } }
    bool Motion(double dt)
    {
        if (previewZoom > 0)
        {
            double scale = Blend(previewZoom, Math.Min(1.03, previewZoom), Clamp(Math.Max(expand, dropWide)));
            RenderTransformOrigin = new Point(.5, 0);
            RenderTransform = new ScaleTransform(scale, scale);
        }
        double over = growOnHover && IsMouseOver && !open ? 1 : 0;
        Spring(ref expand, ref vel, open ? 1 : 0, dt, 277, 26);
        Spring(ref dock, ref dockV, notch ? 1 : 0, dt, 251, 25);
        Spring(ref activity, ref activityV, Active, dt, 360, 29);
        Spring(ref hover, ref hoverV, over, dt, 420, 32);
        change = Clamp(change + dt * 2.7); press = Clamp(press + dt * 3.8);
        double secondsElapsed = dt / tempo;
        double attack = 1 - Math.Exp(-secondsElapsed / .025);
        double release = 1 - Math.Exp(-secondsElapsed / .115);
        lock (spectrum.Levels)
            for (int i = 0; i < bars.Length; i++)
            {
                double target = playing ? spectrum.Levels[i] : 0;
                bars[i] += (target - bars[i]) * (target > bars[i] ? attack : release);
                if (bars[i] < .001) bars[i] = 0;
            }
        waveLevel = Clamp(waveLevel + (playing ? 1 : -1) * dt * 4.5);
        if (change == 1) previous = null;
        InvalidateVisual();
        bool dropping = DropStep(dt);
        return CodeStep(dt) || dropping || playing || waveLevel > 0 || expand != (open ? 1 : 0) || dock != (notch ? 1 : 0) || activity != Active || hover != over || change < 1 || press < 1;
    }
    DateTime deadline, leave, alertUntil;
    int seconds = 300, selected = 300;
    DispatcherTimer tick = new DispatcherTimer();
    static DateTime Now { get { return DateTime.UtcNow; } }
    [DllImport("user32.dll")] static extern void keybd_event(byte k, byte scan, uint flags, UIntPtr extra);
    static void Key(byte k) { keybd_event(k, 0, 0, UIntPtr.Zero); keybd_event(k, 0, 2, UIntPtr.Zero); }
    async void Refresh()
    {
        if (busy || !mediaOn) return;
        busy = true;
        try
        {
            if (manager == null) manager = await Manager.RequestAsync();
            if (!mediaOn) return;
            var s = manager.GetCurrentSession();
            if (s == null) { paused = playing = false; title = artist = key = ""; art = null; duration = progress = 0; return; }
            var state = s.GetPlaybackInfo().PlaybackStatus;
            playing = state == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            paused = state == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
            var t = s.GetTimelineProperties();
            var len = (t.EndTime - t.StartTime).TotalSeconds;
            progress = len > 0 ? Math.Min(1, Math.Max(0, ((t.Position - t.StartTime).TotalSeconds + (playing ? (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds : 0)) / len)) : 0;
            duration = len; position = len * progress; syncedAt = clock.Elapsed.TotalSeconds;
            var p = await s.TryGetMediaPropertiesAsync();
            if (!mediaOn) return;
            var id = s.SourceAppUserModelId + p.Title + p.Artist;
            if (key != id)
            {
                previous = art; change = 0; key = id; title = p.Title ?? ""; artist = p.Artist ?? ""; art = null;
                if (p.Thumbnail != null)
                {
                    using (var stream = await p.Thumbnail.OpenReadAsync())
                    using (var file = stream.AsStreamForRead())
                    {
                        var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 160; b.StreamSource = file; b.EndInit(); b.Freeze(); if (!mediaOn) return; art = b; Tint();
                    }
                }
            }
        }
        catch (Exception e) { error = e.ToString(); }
        finally { busy = false; UpdateAudio(); Animate(); }
    }
    string widgetChoice = "";
    string widgetNames = "";
    CustomWidget custom, paintedWidget;
    SolidColorBrush widgetAccent;
    string paintedColor;
    string WidgetFolder { get { return Path.Combine(Path.GetDirectoryName(config), "widgets"); } }
    bool ShowCustom { get { return custom != null && !open && !playing && codeStart == DateTime.MinValue && !ShowWatch && !timerMode && !alarm && !Notifying; } }

    void UpdateWidgets(System.Collections.Generic.List<CustomWidget> widgets)
    {
        custom = widgetChoice == "-" ? null : widgetChoice.Length == 0 ? (widgets.Count == 0 ? null : widgets[0])
            : widgets.Find(w => StringComparer.OrdinalIgnoreCase.Equals(w.Id, widgetChoice));
        if (prefs == null) return;
        widgets.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        string names = string.Join("\n", widgets.ConvertAll(w => w.Id + ":" + w.Name));
        var picker = Field<ComboBox>("CustomPicker");
        if (picker.ItemsSource != null && names == widgetNames &&
            Equals(picker.SelectedValue, widgetChoice)) return;
        widgetNames = names;
        bool wasBinding = binding;
        binding = true;
        widgets.Insert(0, new CustomWidget { Id = "-", Name = "Выключено" });
        widgets.Insert(0, new CustomWidget { Id = "", Name = "Авто · последний обновлённый" });
        if (!widgets.Exists(w => StringComparer.OrdinalIgnoreCase.Equals(w.Id, widgetChoice)))
            widgets.Add(new CustomWidget { Id = widgetChoice, Name = "Файл виджета отсутствует" });
        picker.ItemsSource = widgets;
        picker.SelectedValue = widgetChoice;
        binding = wasBinding;
    }

    void CreateExampleWidget()
    {
        try
        {
            Directory.CreateDirectory(WidgetFolder);
            var path = Path.Combine(WidgetFolder, "example.json");
            if (!File.Exists(path))
            {
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(file))
                    writer.WriteLine("{ \"name\": \"Мой виджет\", \"value\": \"42\", \"color\": \"#61D8C6\" }");
            }
            widgetChoice = "example";
            SaveOptions();
            ScanCode();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Свои виджеты"); }
    }

    void OpenWidgetFolder()
    {
        try
        {
            Directory.CreateDirectory(WidgetFolder);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + WidgetFolder + "\"");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Папка виджетов"); }
    }

    void DrawCustomWidget(DrawingContext d, double x, double width, double height)
    {
        double center = height / 2;
        if (paintedColor != paintedWidget.Color)
        {
            paintedColor = paintedWidget.Color;
            widgetAccent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(paintedColor));
            widgetAccent.Freeze();
        }
        d.DrawEllipse(widgetAccent, null, new Point(x + 16, center), 3.5, 3.5);
        var value = new FormattedText(paintedWidget.Value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 14, widgetAccent,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double valueWidth = Math.Min(width * .55, Math.Ceiling(value.Width) + 2);
        double right = x + width - 12;
        Label(d, paintedWidget.Name, x + 28, center, 13, white, Math.Max(20, width - valueWidth - 50), false, true);
        Label(d, paintedWidget.Value, right - valueWidth, center, 14, widgetAccent, valueWidth, false, true);
    }

    class LogState
    {
        public long offset;
        public DateTime start, last;
    }
    readonly System.Collections.Generic.Dictionary<string, LogState> logs = new System.Collections.Generic.Dictionary<string, LogState>();
    readonly byte[] chunk = new byte[32768];
    readonly System.Text.RegularExpressions.Regex eventHeader = new System.Text.RegularExpressions.Regex("^\\{\"timestamp\":\"([^\"]+)\"[^}]{0,80}\"type\":\"event_msg\",\"payload\":\\{\"type\":\"(task_started|task_complete|turn_aborted|task_failed)\"");
    string sessions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");
    DateTime boot = Now, codeStart, codeUntil;
    bool codeReading, codeEnabled;
    string codeMessage;
    string runningAgent, completedAgent, lastAgent;
    readonly AgentFeed agentFeed = new AgentFeed();
    string AgentFolder { get { return Path.Combine(Path.GetDirectoryName(config), "agents"); } }
    void OpenAgentFolder()
    {
        try
        {
            Directory.CreateDirectory(AgentFolder);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + AgentFolder + "\"");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Папка агентов"); }
    }
    int codeDuration;
    class CodeResult { public DateTime start; public string message; public int duration; }
    void ReadLog(string path, LogState log, CodeResult result)
    {
        long size = new FileInfo(path).Length;
        if (size == log.offset) return;
        if (size < log.offset) { log.start = DateTime.MinValue; log.offset = 0; }
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            f.Position = Math.Max(log.offset, f.Length - 2097152);
            var prefix = new System.Text.StringBuilder(200);
            long pos = f.Position; int count; string tail = null;
            while ((count = f.Read(chunk, 0, chunk.Length)) > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    pos++; byte ch = chunk[i];
                    if (ch != 10) { if (prefix.Length < 200) prefix.Append((char)ch); continue; }
                    log.offset = pos;
                    tail = prefix.ToString(); var match = eventHeader.Match(tail); prefix.Clear();
                    if (!match.Success) continue;
                    DateTime at;
                    if (!DateTime.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at)) continue;
                    string kind = match.Groups[2].Value;
                    if (kind == "task_started") log.start = at;
                    else
                    {
                        if (log.start != DateTime.MinValue && at >= boot && (Now - at).TotalSeconds < 30)
                        {
                            result.message = kind == "task_complete" ? "Готово" : kind == "turn_aborted" ? "Остановлено" : "Ошибка";
                            result.duration = (int)Math.Max(0, (at - log.start).TotalSeconds);
                        }
                        log.start = DateTime.MinValue;
                    }
                }
            }
            log.last = Now;
            DateTime stampUtc;
            if (tail != null && tail.Length >= 38 && DateTime.TryParse(tail.Substring(14, 24), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out stampUtc)) log.last = stampUtc;
        }
    }
    CodeResult PollCode()
    {
        var result = new CodeResult();
        for (int day = 0; day < 2; day++)
        {
            var dir = Path.Combine(sessions, DateTime.Today.AddDays(-day).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
            if (!Directory.Exists(dir)) continue;
            foreach (string path in Directory.GetFiles(dir, "rollout-*.jsonl"))
            {
                LogState l;
                if (!logs.TryGetValue(path, out l)) logs[path] = l = new LogState();
                try { ReadLog(path, l, result); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (l.start > result.start && (Now - l.start).TotalHours < 12 && (Now - l.last).TotalMinutes < 30) result.start = l.start;
            }
        }
        return result;
    }
    bool CodeActive { get { return codeStart != DateTime.MinValue && (codeEnabled || runningAgent != null); } }
    enum CodeMode { Idle, Work, WithMusic, WithTimer, Done }
    CodeMode Mode
    {
        get
        {
            if (Notifying || alarm) return CodeMode.Idle;
            if (codeMessage != null) return CodeMode.Done;
            if (!CodeActive || open) return CodeMode.Idle;
            if (ShowWatch || timerMode) return CodeMode.WithTimer;
            return playing ? CodeMode.WithMusic : CodeMode.Work;
        }
    }
    bool CodeDone { get { return Mode == CodeMode.Done; } }
    bool CodeMain { get { return Mode == CodeMode.Work || Mode == CodeMode.WithMusic; } }
    bool CodeBubble { get { return Mode == CodeMode.WithTimer; } }
    double mainMix, doneMix, splitMix, sideMix, layoutMix;
    int lastDuration;
    string lastMessage = "Готово";
    DateTime lastCodeStart;
    double mainV, sideV, splitV, layoutV, doneV;
    Watch previousTimer;
    static double Smooth(double x) { x = Clamp(x); return x * x * (3 - 2 * x); }
    static double Blend(double a, double b, double t) { return a + (b - a) * t; }
    bool CodeStep(double dt)
    {
        CodeMode mode = Mode;
        bool done = mode == CodeMode.Done;
        bool main = CodeMain || done || ShowCustom;
        if (ShowCustom) paintedWidget = custom;
        else if (CodeMain || done || mainMix == 0) paintedWidget = null;
        bool side = mode == CodeMode.WithTimer;
        bool split = side || mode == CodeMode.WithMusic;
        if (CodeActive) lastCodeStart = codeStart;
        if (done) { lastMessage = codeMessage; lastDuration = codeDuration; lastAgent = completedAgent; }
        if (side && ShowWatch) previousTimer = watch;
        Spring(ref mainMix, ref mainV, main ? 1 : 0, dt, 530, 43);
        Spring(ref sideMix, ref sideV, side ? 1 : 0, dt, 530, 43);
        Spring(ref splitMix, ref splitV, split ? 1 : 0, dt, 440, 40);
        Spring(ref layoutMix, ref layoutV, main || side ? 1 : 0, dt, 400, 38);
        Spring(ref doneMix, ref doneV, done ? 1 : 0, dt, 330, 35);
        if (sideMix == 0) previousTimer = null;
        return mainMix != (main ? 1 : 0) || sideMix != (side ? 1 : 0) || splitMix != (split ? 1 : 0) || layoutMix != (main || side ? 1 : 0) || doneMix != (done ? 1 : 0);
    }
    async void ScanCode()
    {
        if (codeReading) return;
        bool readCodex = codeEnabled;
        codeReading = true;
        try
        {
            AgentStatus active = null, finished = null;
            System.Collections.Generic.List<CustomWidget> widgets = null;
            var result = await System.Threading.Tasks.Task.Run(() =>
            {
                widgets = CustomWidget.ReadAll(WidgetFolder);
                agentFeed.Read(AgentFolder, Now, out active, out finished);
                return readCodex ? PollCode() : new CodeResult();
            });
            UpdateWidgets(widgets);
            if (!codeEnabled) result = new CodeResult();
            runningAgent = null;
            if (active != null && active.Started >= result.start)
            {
                runningAgent = active.Name;
                result.start = active.Started;
            }
            string finishedAgent = null;
            if (finished != null)
            {
                finishedAgent = finished.Name;
                result.message = finished.State == "done" ? "Готово" : finished.State == "error" ? "Ошибка" : "Остановлено";
                result.duration = (int)Math.Min(int.MaxValue, (finished.Updated - finished.Started).TotalSeconds);
            }
            if (result.start != DateTime.MinValue && result.start != codeStart) codeMessage = null;
            codeStart = result.start;
            if (result.message != null && !alarm && !Notifying)
            {
                completedAgent = finishedAgent; codeMessage = result.message; codeDuration = result.duration; codeUntil = Now.AddSeconds(5); Toggle(false);
            }
            Animate(); InvalidateVisual();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { codeReading = false; }
    }
    void CloseCode() { codeMessage = null; Animate(); InvalidateVisual(); }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    void OpenAgent()
    {
        if ((CodeDone ? completedAgent : runningAgent) == null) { OpenCode(); return; }
        if (CodeDone) CloseCode();
        OpenAgentFolder();
    }

    void OpenCode()
    {
        if (CodeDone) CloseCode();
        try
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("ChatGPT"))
            {
                using (p)
                {
                    var h = p.MainWindowHandle;
                    if (h == IntPtr.Zero) continue;
                    if (IsIconic(h)) ShowWindowAsync(h, 9);
                    if (SetForegroundWindow(h)) return;
                }
            }
            System.Diagnostics.Process.Start("explorer.exe", @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App");
        }
        catch (Exception) { tray.ShowBalloonTip(2000, "Island", "Не удалось открыть Codex", Forms.ToolTipIcon.Info); }
    }
    static readonly Geometry cloud = Geometry.Parse("M -7.1,2.7 C -10.1,.2 -8.9,-4.2 -5.6,-5.2 C -4.6,-8.7 -.4,-9.7 2.2,-7.3 C 5.9,-8 8.3,-4.7 7.3,-1.8 C 10.1,1.1 8.3,5.4 5.2,5.7 C 3.2,9.3 -.5,9.2 -2.7,7.1 C -6.3,7.9 -8.3,5.1 -7.1,2.7 Z M -3.3,-2.3 L -1.6,0 -3.3,2.3 M 1,2.3 L 3.9,2.3");
    static readonly Pen logoPen = new Pen(Brushes.White, 1.85) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    void Cloud(DrawingContext d, double x, double y, double scale = 1)
    {
        d.PushTransform(new TranslateTransform(x, y));
        d.PushTransform(new ScaleTransform(scale, scale));
        d.DrawGeometry(null, logoPen, cloud);
        d.Pop(); d.Pop();
    }
    void DrawCode(DrawingContext d, double x, double w, double h, double done)
    {
        double cy = h / 2;
        Cloud(d, x + 17 + 13 * done, cy, .9 + .36 * done);
        if (done < .26)
        {
            int secs = lastCodeStart == DateTime.MinValue ? lastDuration : (int)Math.Max(0, (Now - lastCodeStart).TotalSeconds);
            string digits = Countdown(secs);
            double right = x + w - 10;
            if (runningAgent != null)
                Label(d, runningAgent, x + 36, cy, 13, white, Math.Max(20, w - 110), false, true);
            d.PushOpacity(1 - Smooth(done / .26));
            for (int i = digits.Length - 1; i >= 0; i--)
            {
                double width = digits[i] == ':' ? 4.7 : 8.7;
                right -= width;
                Label(d, digits[i].ToString(), right, cy - .35, 13.3, B("A3A3A7"), width + 2, true, true);
            }
            d.Pop();
        }
        if (done > .30)
        {
            d.PushOpacity(Smooth((done - .30) / .70));
            d.PushTransform(new TranslateTransform(0, 6 * (1 - done)));
            Label(d, lastAgent ?? "Codex", x + 56, cy - 10, 16.5, white, 184, false, true);
            Label(d, lastMessage + "  ·  " + Countdown(lastDuration), x + 56, cy + 11, 13.5, lastMessage == "Готово" ? B("77E1B4") : muted, 192);
            double cx = x + w - 36;
            d.DrawEllipse(tile, null, new Point(cx, cy), 19, 19);
            var pen = new Pen(white, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            d.DrawLine(pen, new Point(cx - 5, cy - 5), new Point(cx + 5, cy + 5));
            d.DrawLine(pen, new Point(cx + 5, cy - 5), new Point(cx - 5, cy + 5));
            d.Pop(); d.Pop();
        }
    }
    class Watch
    {
        public int left, total, index;
        public bool pause;
        public string name;
        public DateTime seen;
        public int Seconds { get { return pause ? left : Math.Max(0, left - (int)(Now - seen).TotalSeconds); } }
    }
    Watch watch, second, notice;
    DateTime noticeUntil;
    bool Notifying { get { return notice != null; } }
    bool Same(Watch a, Watch b) { return a != null && b != null && a.index == b.index && a.name == b.name; }
    void NotifyDone(Watch item)
    {
        if (item == null || item.pause) return;
        notice = item; noticeUntil = Now.AddSeconds(10); musicView = false;
        Toggle(true); Animate(); InvalidateVisual();
    }
    void CloseNotice()
    {
        notice = null; if (!alarm) Toggle(false); InvalidateVisual();
    }
    void CheckDone(Watch item, Watch[] latest)
    {
        if (item == null || item.pause) return;
        foreach (var v in latest) if (Same(item, v))
            {
                if (v.left == 0) NotifyDone(item);
                return;
            }
        if (item.Seconds == 0) NotifyDone(item);
    }
    void DrawNotice(DrawingContext d, double e)
    {
        if (e <= .1) return;
        d.PushOpacity(Clamp((e - .1) / .9));
        var ink = B("FF9939");
        Label(d, "Таймер", 43, 37, 24.5, ink, 199, false, true);
        Box(d, B("593112"), 257, 16.5, 43, 43, 21.5);
        Box(d, B("313131"), 307, 16.5, 43, 43, 21.5);
        var stroke = new Pen(ink, 2.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        d.DrawGeometry(null, stroke, repeatArrow);
        var p = new Pen(white, 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        d.DrawLine(p, new Point(322, 31.5), new Point(335, 44.5)); d.DrawLine(p, new Point(322, 44.5), new Point(335, 31.5));
        d.Pop();
    }
    static readonly Geometry repeatArrow = Geometry.Parse("M 287,39.5 A 8.5,8.5 0 1 1 278.5,31 L 282,31 M 278,27 L 282,31 278,35");
    void NoticeClick(Point p)
    {
        double y = p.Y - 10 * (1 - Clamp(dock)) - 38;
        bool repeat = Math.Abs(p.X - 278.5) <= 24;
        if (Math.Abs(y) > 25 || (!repeat && Math.Abs(p.X - 328.5) > 24)) return;
        if (Notifying)
        {
            targetWatch = notice; command = repeat ? 3 : 4; CloseNotice(); Scan();
        }
        else
        {
            Reset(); if (repeat) { timerMode = true; TimerClick(); } else timerMode = false;
            Toggle(false); InvalidateVisual();
        }
    }
    bool scanning, musicView;
    int command;
    Watch targetWatch;
    static int ParseTime(string s)
    {
        int value = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(s, @"(\d+)\s*(ч|мин|сек|hour|min|sec|hr|h|m|s)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            string unit = m.Groups[2].Value.ToLowerInvariant();
            value += int.Parse(m.Groups[1].Value) * ("чh".Contains(unit.Substring(0, 1)) ? 3600 : "мm".Contains(unit.Substring(0, 1)) ? 60 : 1);
        }
        return value;
    }
    static AutomationElement ById(AutomationElement root, string id)
    {
        return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
    }
    static Watch[] ReadTimers(int action, Watch target)
    {
        var list = new System.Collections.Generic.List<Watch>();
        var procs = System.Diagnostics.Process.GetProcessesByName("Time");
        if (procs.Length == 0) return null;
        int pid = procs[0].Id; foreach (var p in procs) p.Dispose();
        var filter = new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "Часы"), new PropertyCondition(AutomationElement.NameProperty, "Clock"), new PropertyCondition(AutomationElement.NameProperty, "Windows Clock"));
        foreach (AutomationElement root in AutomationElement.RootElement.FindAll(TreeScope.Children, filter))
        {
            if (root.Current.IsOffscreen && action == 0) return null;
            var cards = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "TimerViewGrid"));
            if (cards.Count == 0) return null;
            int i = 0;
            foreach (AutomationElement card in cards)
            {
                if (card.Current.ProcessId != pid) continue;
                int index = i++;
                var reset = ById(card, "TimerResetButton");
                if (reset == null || (!reset.Current.IsEnabled && action != 3)) continue;
                var play = ById(card, "TimerPlayPauseButton"); var text = ById(card, "TimerValueText");
                if (play == null || text == null) continue;
                var name = ById(card, "TimerNameText");
                string title = name == null ? "Таймер" : name.Current.Name;
                var info = card.Current.Name.Split(',');
                int left = ParseTime(text.Current.Name);
                var item = new Watch { index = index, name = title, left = left, total = info.Length >= 3 ? Math.Max(left, ParseTime(info[info.Length - 2])) : left, seen = Now, pause = System.Text.RegularExpressions.Regex.IsMatch(play.Current.Name, "приостанов|запуск|resume|start|paused", System.Text.RegularExpressions.RegexOptions.IgnoreCase) };
                if (action != 0 && target != null && target.index == index && target.name == title)
                {
                    if (action == 3 || action == 4)
                    {
                        if (reset.Current.IsEnabled)
                        {
                            if (left > 0 || !System.Text.RegularExpressions.Regex.IsMatch(text.Current.Name, @"^\s*0\s")) return null;
                            ((InvokePattern)reset.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            if (action == 4) return null;
                            for (int k = 0; k < 16 && reset.Current.IsEnabled; k++) System.Threading.Thread.Sleep(60);
                        }
                        if (action == 3 && !reset.Current.IsEnabled && ParseTime(text.Current.Name) == target.total)
                            ((InvokePattern)play.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                        return null;
                    }
                    if (action == 2 && !item.pause)
                    {
                        ((InvokePattern)play.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                        for (int retry = 0; retry < 12; retry++)
                        {
                            System.Threading.Thread.Sleep(60);
                            if (System.Text.RegularExpressions.Regex.IsMatch(play.Current.Name, "приостанов|запуск|resume|start|paused", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) break;
                            if (retry == 11) return null;
                        }
                    }
                    var button = action == 1 ? play : reset;
                    ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    return null;
                }
                if (left > 0 || System.Text.RegularExpressions.Regex.IsMatch(text.Current.Name, @"^\s*0\s")) list.Add(item);
            }
            list.Sort((l, r) => l.pause != r.pause ? (l.pause ? 1 : -1) : l.left.CompareTo(r.left));
            return list.ToArray();
        }
        return null;
    }
    void ClockAction(int code)
    {
        if (watch == null) return;
        command = code; targetWatch = watch; Scan();
    }
    async void Scan()
    {
        if (scanning || !clocksOn) return;
        scanning = true;
        int action = command; Watch target = targetWatch; command = 0;
        try
        {
            var result = await System.Threading.Tasks.Task.Run(() => ReadTimers(action, target));
            if (result != null && clocksOn)
            {
                CheckDone(watch, result); CheckDone(second, result);
                result = Array.FindAll(result, v => v.left > 0);
                if (watch != null && open && result.Length > 1 && result[1].index == watch.index) { var temp = result[0]; result[0] = result[1]; result[1] = temp; }
                bool fresh = watch == null && result.Length > 0;
                if (!CodeDone && !Notifying && watch != null && result.Length == 0) Toggle(false);
                watch = result.Length > 0 ? result[0] : null; second = result.Length > 1 ? result[1] : null;
                if (fresh && !Notifying && !CodeDone) { musicView = false; Toggle(false); }
                Animate(); InvalidateVisual();
            }
        }
        catch (Exception) { }
        finally { scanning = false; if (command != 0) Scan(); }
    }
    static string Countdown(int s) { return s >= 3600 ? (s / 3600) + ":" + ((s / 60) % 60).ToString("00") + ":" + (s % 60).ToString("00") : Clock(s); }
    static Brush amber { get { return B("FF9F0A"); } }
    void Ring(DrawingContext d, double x, double y, double progress, bool hold)
    {
        var pen = new Pen(amber, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var c = new Point(x, y);
        d.DrawEllipse(null, new Pen(B("513316"), 2.4), c, 9.5, 9.5);
        double t = Clamp(progress) * Math.PI * 2;
        if (progress > .998) d.DrawEllipse(null, pen, c, 9.5, 9.5);
        else if (progress > 0)
        {
            var g = new StreamGeometry(); using (var f = g.Open())
            {
                f.BeginFigure(new Point(x, y - 9.5), false, false);
                f.ArcTo(new Point(x + 9.5 * Math.Sin(t), y - 9.5 * Math.Cos(t)), new Size(9.5, 9.5), 0, t > Math.PI, SweepDirection.Clockwise, true, true);
            }
            d.DrawGeometry(null, pen, g);
        }
        if (hold) { Box(d, amber, x - 3, y - 4, 2.2, 8, 1); Box(d, amber, x + .8, y - 4, 2.2, 8, 1); }
        else d.DrawLine(pen, new Point(x + 2 * Math.Sin(t), y - 2 * Math.Cos(t)), new Point(x + 5.5 * Math.Sin(t), y - 5.5 * Math.Cos(t)));
    }
    bool Pair { get { return watch != null && (second != null || playing || running); } }
    bool ShowWatch { get { return watch != null && !musicView && !alarm; } }
    void DrawWatch(DrawingContext d, double e, double x, double w, Watch watch)
    {
        int left = watch.Seconds;
        string digits = Countdown(left);
        if (e < 1)
        {
            d.PushOpacity(1 - e);
            Ring(d, x + 19, 18.5 + hover, (double)left / Math.Max(1, watch.total), watch.pause);
            if (!Pair || CodeBubble || sideMix > .01 || dock > .5) Label(d, digits, x + w - (left >= 3600 ? 91 : left >= 600 ? 67 : 55) - 6 * Clamp(dock), 18.5 + hover, 16, amber, left >= 3600 ? 87 : left >= 600 ? 63 : 51, true, true);
            d.Pop();
        }
        if (e > .25)
        {
            d.PushOpacity((e - .25) / .75);
            Box(d, B("553113"), 29, 16, 44, 44, 22); Box(d, B("303033"), 80, 16, 44, 44, 22);
            if (!watch.pause) { Box(d, amber, 44, 28, 5.8, 20, 1.8); Box(d, amber, 52.4, 28, 5.8, 20, 1.8); }
            else { d.PushTransform(new TranslateTransform(51, 38)); d.PushTransform(new ScaleTransform(.68, .68)); d.DrawGeometry(amber, null, playIcon); d.Pop(); d.Pop(); }
            var p = new Pen(white, 3.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            d.DrawLine(p, new Point(96, 32), new Point(108, 44)); d.DrawLine(p, new Point(96, 44), new Point(108, 32));
            double size = left >= 3600 ? 28 : left >= 600 ? 35 : 40;
            Label(d, watch.pause ? "Пауза" : "Таймер", 132, 47, 14, amber, 78, true, true);
            Label(d, digits, 208, 37, size, amber, 148, true);
            d.Pop();
        }
    }
    void Toggle(bool value)
    {
        if (value && dropOpen) ShowDrop(false);
        if (open == value || (value && EmptyPlayer)) return;

        open = value; Animate(); leave = Now.AddSeconds(4);

    }
    void Update()
    {
        UpdateDrop();
        if (settingsSignal != null && settingsSignal.WaitOne(0)) ShowPanel();
        if (open && EmptyPlayer) Toggle(false);
        if (second != null && second.Seconds == 0) { NotifyDone(second); second = null; }
        if (watch != null && watch.Seconds == 0) { NotifyDone(watch); watch = second; second = null; }
        if (Notifying)
        {
            if (Now >= noticeUntil) CloseNotice();
            else InvalidateVisual();
        }
        if (!open && expand == 0) musicView = false;
        if (running)
        {
            seconds = Math.Max(0, (int)Math.Ceiling((deadline - Now).TotalSeconds));
            if (seconds == 0) { running = false; alarm = true; timerMode = true; alertUntil = Now.AddSeconds(8); Toggle(true); System.Media.SystemSounds.Exclamation.Play(); }
        }
        if (alarm && Now > alertUntil) { Reset(); if (!Notifying) Toggle(false); }
        if (codeMessage != null && (Now >= codeUntil || Notifying || alarm)) CloseCode();
        if (open && !CodeDone && !Notifying && !IsMouseOver && !alarm && Now > leave) Toggle(false);
        if (!open && expand == 0 && !running && !alarm && seconds == selected) timerMode = false;
        if (activity != Active || playing) Animate();
        if (running || alarm) InvalidateVisual();
    }
    void Reset() { alarm = running = false; seconds = selected; }
    void TimerClick()
    {
        if (alarm) { Reset(); InvalidateVisual(); return; }
        running = !running; if (running) deadline = Now.AddSeconds(seconds);
    }
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Animate(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); hot = 2; LeaveDrop(); Animate(); leave = Now.AddMilliseconds(850); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (dropOpen) { TurnPage(e.Delta < 0 ? 1 : -1); e.Handled = true; return; }
        if (wheelAudio) Key((byte)(e.Delta > 0 ? 175 : 174));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (DropPress(p)) { e.Handled = true; return; }
        p.X -= compactShift;
        if (CodeDone) { if (p.X >= 293) CloseCode(); else OpenAgent(); return; }
        if (CodeBubble && p.X > secondaryStart) { OpenAgent(); return; }
        if (ShowCustom) { OpenWidgetFolder(); return; }
        if (CodeMain)
        {
            if (playing && p.X > secondaryStart) { musicView = true; Toggle(true); } else OpenAgent();
            return;
        }
        if (Notifying || alarm) { NoticeClick(p); return; }
        if (!open)
        {
            if (Pair && p.X > secondaryStart)
            {
                if (second != null) { var tmp = watch; watch = second; second = tmp; }
                else { musicView = true; timerMode = running && !playing; }
            }
            Toggle(true); return;
        }
        if (expand < .95) return;
        if (ShowWatch) { if (p.X >= 25 && p.X < 128 && Math.Abs(p.Y - (38 + 10 * (1 - Clamp(dock)))) <= 24) ClockAction(p.X < 77 ? 1 : 2); else Toggle(false); return; }
        if (timerMode)
        {
            if (p.Y > 94 && p.Y < 158)
            {
                if (p.X < 89) TimerClick();
                else if (p.X > 291) { Reset(); timerMode = false; Toggle(false); }
                else if (!running) { selected = p.X < 162 ? 60 : p.X < 216 ? 300 : 1500; Reset(); }
                InvalidateVisual(); return;
            }
        }
        else if (ControlAt(p) != 2)
        {
            pressed = ControlAt(p); press = 0; Animate(); Key((byte)(pressed < 0 ? 177 : pressed == 0 ? 179 : 176)); return;
        }
        Toggle(false);
    }
    static class Palette
    {
        public static readonly System.Collections.Generic.Dictionary<string, SolidColorBrush> Colors = new System.Collections.Generic.Dictionary<string, SolidColorBrush>();
    }
    static SolidColorBrush B(string s)
    {
        SolidColorBrush b;
        var colors = Palette.Colors;
        if (!colors.TryGetValue(s, out b)) { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + s)); b.Freeze(); colors[s] = b; }
        return b;
    }
    readonly System.Collections.Generic.Dictionary<string, DrawingGroup> textCache = new System.Collections.Generic.Dictionary<string, DrawingGroup>();
    double lastDpi;
    readonly Pen edge = new Pen(B("282829"), .65);
    static Brush white = Brushes.White, muted = B("A5A5AD"), orange = B("FFAA40"), tile = B("222226"), mint = B("5CE8B2");
    void Box(DrawingContext d, Brush b, double x, double y, double w, double h, double r) { d.DrawRoundedRectangle(b, null, new Rect(x, y, w, h), r, r); }
    static FontFamily uiFont;
    static FontFamily UiFont { get { return uiFont ?? (uiFont = new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#Inter, Segoe UI")); } }
    void Label(DrawingContext d, string s, double x, double y, double size, Brush ink, double width, bool center = false, bool bold = false, string face = "Inter")
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi != lastDpi || textCache.Count > 160) { textCache.Clear(); lastDpi = dpi; }
        string id = width + "|" + size + "|" + ink.GetHashCode() + "|" + face + "|" + center + bold + s;
        DrawingGroup drawing;
        if (!textCache.TryGetValue(id, out drawing))
        {
            var f = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(face == "Inter" ? UiFont : new FontFamily(face), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            f.MaxTextWidth = width; f.MaxLineCount = 1; f.Trimming = TextTrimming.CharacterEllipsis;
            if (center) f.TextAlignment = TextAlignment.Center;
            drawing = new DrawingGroup();
            using (var ctx = drawing.Open()) ctx.DrawText(f, new Point(0, -f.Height / 2));
            drawing.Freeze(); textCache[id] = drawing;
        }
        d.PushTransform(new TranslateTransform(x, y)); d.DrawDrawing(drawing); d.Pop();
    }
    LinearGradientBrush fallback;
    void Cover(DrawingContext d, double x, double y, double n)
    {
        var rect = new Rect(x, y, n, n);
        d.PushClip(new RectangleGeometry(rect, n * .24, n * .24));
        if (previous != null && change < 1) d.DrawImage(previous, rect);
        d.PushOpacity(1 - Math.Pow(1 - change, 3));
        if (art != null) d.DrawImage(art, rect);
        else
        {
            if (fallback == null)
            {
                var g = new LinearGradientBrush(); g.StartPoint = new Point(0, 0); g.EndPoint = new Point(.85, 1);
                g.GradientStops.Add(new GradientStop(B("FFAA70").Color, 0)); g.GradientStops.Add(new GradientStop(B("FF467C").Color, .41)); g.GradientStops.Add(new GradientStop(B("7733F2").Color, 1));
                g.Freeze(); fallback = g;
            }
            d.DrawRectangle(fallback, null, rect);
            d.PushTransform(new TranslateTransform(x, y)); d.PushTransform(new ScaleTransform(n / 56, n / 56)); Label(d, "\uEC4F", 0, 28, 32, white, 56, true, false, "Segoe MDL2 Assets"); d.Pop(); d.Pop();
        }
        d.Pop(); d.Pop();
    }
    void Tint()
    {
        var b = new FormatConvertedBitmap(art, PixelFormats.Bgra32, null, 0);
        var data = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(data, b.PixelWidth * 4, 0);
        double rr = 0, gg = 0, bb = 0, sum = 1;
        for (int i = 0; i < data.Length; i += 44)
        {
            double r = data[i + 2], g = data[i + 1], v = data[i], s = Math.Max(r, Math.Max(g, v)) - Math.Min(r, Math.Min(g, v));
            rr += r * s; gg += g * s; bb += v * s; sum += s;
        }
        double f = 160 / Math.Max(1, Math.Max(rr, Math.Max(gg, bb)));
        accent = sum < 500 ? B("EAB7FE") : new SolidColorBrush(Color.FromRgb((byte)(91 + rr * f), (byte)(91 + gg * f), (byte)(91 + bb * f)));
    }
    void Wave(DrawingContext d, double x, double y)
    {
        double level = waveLevel * waveLevel * (3 - 2 * waveLevel);
        for (int i = 0; i < 6; i++)
        {
            double h = 2 + 16 * level * bars[i];
            double left = x + i * 3.7;
            if (level < 1) Box(d, B("909093"), left, y - h / 2, 2, h, 1);
            if (level > 0)
            {
                if (level < 1) d.PushOpacity(level);
                Box(d, accent, left, y - h / 2, 2, h, 1);
                if (level < 1) d.Pop();
            }
        }
    }
    Geometry Shape(double x, double y, double w, double h, double r)
    {
        double z = x + w, n = Clamp(dock);
        // Notch has a flat top, concave shoulders and tighter lower corners.
        r = Blend(r, Math.Min(r, 12 + 11 * Clamp((h - 37) / 135)), n);
        double a = Blend(r, -12, n), t = Blend(r, 10, n);
        double top = y - .55 * n, bottom = y + h;
        var g = new StreamGeometry();
        using (var b = g.Open())
        {
            b.BeginFigure(new Point(x + a, top), true, true);
            b.BezierTo(new Point(x + .45 * a, top), new Point(x, top + .45 * t), new Point(x, top + t), true, true);
            b.LineTo(new Point(x, bottom - r), true, true);
            b.BezierTo(new Point(x, bottom - .448 * r), new Point(x + .448 * r, bottom), new Point(x + r, bottom), true, true);
            b.LineTo(new Point(z - r, bottom), true, true);
            b.BezierTo(new Point(z - .448 * r, bottom), new Point(z, bottom - .448 * r), new Point(z, bottom - r), true, true);
            b.LineTo(new Point(z, top + t), true, true);
            b.BezierTo(new Point(z, top + .45 * t), new Point(z - .45 * a, top), new Point(z - a, top), true, true);
        }
        return g;
    }
    static readonly Geometry playIcon = Geometry.Parse("M -10,-10.9 C -10,-13.6 -7.9,-14.5 -5.6,-13.1 L 12,-2.5 Q 16,0 12,2.5 L -5.6,13.1 C -7.9,14.5 -10,13.6 -10,10.9 Z");
    static readonly Geometry skipIcon = Geometry.Parse("M -16,-8 C -16,-10.3 -14.3,-11 -12.4,-9.8 L -1.6,-2.7 L -1.6,-8 C -1.6,-10.3 .1,-11 2,-9.8 L 15,-1.9 Q 18,0 15,1.9 L 2,9.8 C .1,11 -1.6,10.3 -1.6,8 L -1.6,2.7 L -12.4,9.8 C -14.3,11 -16,10.3 -16,8 Z");
    int hot = 2;
    int ControlAt(Point p)
    {
        if (!open || timerMode || expand < .95 || Math.Abs(p.Y - 10 * (1 - Clamp(dock)) - 140) > 25) return 2;
        int side = (int)Math.Round((p.X - 190) / 76);
        return Math.Abs(side) <= 1 && Math.Abs(p.X - 190 - 76 * side) <= 32 ? side : 2;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (DropMove(e)) return;
        int next = ControlAt(e.GetPosition(this));
        if (next != hot) { hot = next; InvalidateVisual(); }
    }
    void Transport(DrawingContext d, int side)
    {
        double x = 190 + side * 76;
        d.PushTransform(new TranslateTransform(x, 140));
        double pulse = side == pressed ? Math.Sin(Math.PI * press) : 0;
        double scale = (hot == side ? 1.06 : 1) - .18 * pulse;
        if (hot == side) d.DrawEllipse(B("242426"), null, new Point(0, 0), 23, 23);
        d.PushTransform(new ScaleTransform(side < 0 ? -scale : scale, scale));
        Brush ink = pulse > .5 ? B("C9C9CB") : white;
        if (side != 0) d.DrawGeometry(ink, null, skipIcon);
        else if (playing)
        {
            Box(d, ink, -10.5, -13, 8, 26, 2.6); Box(d, ink, 2.5, -13, 8, 26, 2.6);
        }
        else d.DrawGeometry(ink, null, playIcon);
        d.Pop(); d.Pop();
    }
    static string Clock(double t) { int s = (int)Math.Max(0, t); return (s / 60) + ":" + (s % 60).ToString("00"); }
    bool IdlePanel
    {
        get { return !open && expand == 0 && Active == 0 && !alarm && !CodeActive && !CodeDone && !ShowCustom; }
    }

    Rect sideFileBounds = Rect.Empty;
    double compactShift, secondaryStart, compactWidth;

    protected override void OnRender(DrawingContext d)
    {
        sideFileBounds = Rect.Empty;
        compactShift = compactWidth = 0;
        secondaryStart = double.PositiveInfinity;
        if (dropMix < 1 && !(hideIdle && IdlePanel))
        {
            if (dropMix > 0) d.PushOpacity(1 - Smooth(dropMix / .48));
            DrawActivities(d);
            if (dropMix > 0) d.Pop();
        }
        DrawDrop(d);
    }

    void DrawActivities(DrawingContext d)
    {
        double e = Clamp(expand), a = Clamp(activity), n = Clamp(dock);
        double small = 125 + 39 * dock + (65 - 39 * dock) * activity + 9 * hover + 10 * Math.Sin(Math.PI * change) * a;
        bool pair = !Notifying && Pair && ShowWatch;
        if (ShowWatch || Notifying || alarm) small = (pair ? 156 : 202) + hover * 6;
        double w = small + (352 - small) * expand, h = 37 + ((ShowWatch || Notifying || alarm) ? 39 : 135) * expand + 2 * hover;
        double y = 10 * (1 - n);
        double layout = Clamp(layoutMix), done = Clamp(doneMix), split = Clamp(splitMix), side = Smooth(sideMix), main = Smooth(mainMix);
        double mid = Blend(190 - (pair ? 22 * (1 - e) : 0), 190 - 23 * split, layout);
        w = Blend(w, Blend(244 - 46 * split + 4 * hover, 332, done), layout);
        h = Blend(h, Blend(37 + 2 * hover, 76, done), layout);
        double x = mid - w / 2;
        // Fit every compact activity under one centered top edge. Keep the
        // existing content coordinates and undo this translation for clicks.
        double right = x + w;
        double paired = pair ? (1 - e) * (1 - layout) : 0;
        double extra = 44 * Clamp(paired + split);
        double fileFade = n > .5 && AllowDrop && HasFiles && !IdlePanel && !Notifying && !alarm && !CodeDone
            ? 1 - Smooth(e / .48) : (SideShelf ? 1 : 0);
        double files = shelf.Items.Count == 1 ? 44 : 66;
        double extension = extra + files * fileFade;
        if (extra > 0) secondaryStart = n > .5 ? right : (pair && !CodeBubble ? 253 : 269);
        compactWidth = w + n * extension;
        compactShift = n * (190 - mid - extension / 2);
        d.PushTransform(new TranslateTransform(compactShift, 0));
        var shape = Shape(x, y, compactWidth, h, Math.Min(h / 2, 18.5 + 19 * e + 20 * done + hover));
        d.DrawGeometry(Brushes.Black, edge, shape);
        if (n == 1) d.PushClip(shape);
        if (extra > 0 && n > 0)
        {
            d.PushOpacity(n * extra / 44);
            Box(d, B("343438"), right, y + h / 2 - 9, 1, 18, .5);
            d.Pop();
        }
        if (pair && e < 1 && layout < 1)
        {
            double px = Blend(280, right + extra / 2, n), py = y + Blend(18.5, h / 2, n);
            d.PushOpacity(paired);
            if (n < 1) d.DrawEllipse(Brushes.Black, null, new Point(px, py), 18.5, 18.5);
            if (second != null) Ring(d, px, py, (double)second.Seconds / Math.Max(1, second.total), second.pause);
            else if (playing) Cover(d, px - 12, py - 12, 24);
            else Ring(d, px, py, (double)seconds / selected, false);
            d.Pop();
        }
        if (split > .14)
        {
            double sx = Blend(289, right + extra / 2, n), sy = y + 18.5 + hover;
            double zoom = .55 + .45 * split;
            d.PushOpacity(Smooth((split - .14) / .86));
            d.PushTransform(new ScaleTransform(zoom, zoom, sx, sy));
            if (n < 1) d.DrawEllipse(Brushes.Black, edge, new Point(sx, sy), 18.5, 18.5);
            if (side > .5) { d.PushOpacity(Smooth((side - .5) / .5)); Cloud(d, sx, sy, .92); d.Pop(); }
            if (side < .5 && playing) { d.PushOpacity(1 - Smooth(side / .5)); Cover(d, sx - 11.5, sy - 11.5, 23); d.Pop(); }
            d.Pop(); d.Pop();
        }
        d.PushClip(shape);
        d.PushTransform(new TranslateTransform(0, y));
        bool timer = timerMode && (running || seconds != selected || alarm || open || e > .02);
        if (main > 0) { d.PushOpacity(Smooth((main - .5) / .5)); if (paintedWidget != null) DrawCustomWidget(d, x, w, h); else DrawCode(d, x, w, h, done); d.Pop(); }
        if (main < 1)
        {
            d.PushOpacity(1 - Smooth(main / .5));
            if (Notifying || alarm) DrawNotice(d, e);
            else if (ShowWatch) DrawWatch(d, e, x, w, watch);
            else if (previousTimer != null && side > .01) DrawWatch(d, 0, x, w, previousTimer);
            else if (timer)
            {
                if (e < 1)
                {
                    d.PushOpacity(1 - e);
                    Ring(d, x + 19, 18.5 + hover, (double)seconds / selected, !running);
                    Label(d, Clock(seconds), 190 + w / 2 - 61, 18, 16, orange, 52, true, true); d.Pop();
                }
                if (e > .35)
                {
                    d.PushOpacity((e - .35) / .65);
                    Label(d, alarm ? "Готово" : Clock(seconds), 30, 53, 48, orange, 320, true);
                    Box(d, B("41270E"), 35, 91, 52, 52, 26); Box(d, tile, 293, 91, 52, 52, 26);
                    Label(d, running ? "\uE769" : "\uE768", 35, 117, 20, orange, 52, true, false, "Segoe MDL2 Assets");
                    Label(d, "\uE711", 293, 117, 19, white, 52, true, false, "Segoe MDL2 Assets");
                    if (!running && !alarm) for (int i = 0; i < 3; i++)
                        {
                            int m = new int[] { 1, 5, 25 }[i]; Label(d, m + "м", 110 + i * 54, 117, 16, selected == m * 60 ? orange : muted, 52, true, true);
                        }
                    else Label(d, alarm ? "Время вышло" : "Таймер", 105, 117, 16, muted, 170, true);
                    d.Pop();
                }
            }
            else if (HasTrack)
            {
                d.PushOpacity(Math.Max(a, e));
                double inset = (3 + 5 * e) * Math.Sin(change * Math.PI);
                Cover(d, x + 9 + 12 * expand + inset, 7 + 11.5 * expand + inset + hover, 23 + 33 * expand - 2 * inset);
                Wave(d, 190 + w / 2 - 31 - 13 * expand, 18.5 + 27 * expand + hover); d.Pop();
                if (e > .36)
                {
                    double elapsed = playing ? Math.Min(2, clock.Elapsed.TotalSeconds - syncedAt) : 0;
                    double pos = Math.Min(duration, position + elapsed);
                    double fraction = duration > 0 ? Clamp(pos / duration) : 0;
                    double fade = (e - .36) / .64;
                    d.PushOpacity(fade * fade * (3 - 2 * fade));
                    d.PushTransform(new TranslateTransform(0, (expand - 1) * 21));
                    d.PushOpacity(Clamp(change * 2)); d.PushTransform(new TranslateTransform(0, 9 * Math.Pow(1 - change, 2)));
                    Label(d, title, 103, 35, 16.5, white, 196, false, true);
                    Label(d, artist, 103, 56, 14.5, muted, 201);
                    d.Pop(); d.Pop();
                    Label(d, duration > 0 ? Clock(pos) : "–:––", 24, 97, 12, muted, 48, true, true);
                    Label(d, duration > 0 ? "−" + Clock(duration - pos) : "–:––", 307, 97, 12, muted, 51, true, true);
                    Box(d, B("363639"), 75, 95, 230, 5, 2.5);
                    if (fraction > 0) Box(d, B("C5C5C8"), 75, 95, 230 * fraction, 5, 2.5);
                    for (int i = -1; i <= 1; i++) Transport(d, i);
                    d.Pop(); d.Pop();
                }
            }
            d.Pop();
        }
        d.Pop(); d.Pop();
        if (fileFade > 0)
        {
            d.PushOpacity(Smooth(fileFade));
            if (fileFade < 1) d.PushTransform(new ScaleTransform(fileFade, fileFade, right + extra, y + h / 2));
            DrawSideFiles(d, right + extra, y, files, h, n);
            if (fileFade < 1) d.Pop();
            d.Pop();
        }
        if (n == 1) d.Pop();
        d.Pop();
    }
    bool growOnHover = true, wheelAudio = true;
    Island sample;
    int sampleId;
    readonly DispatcherTimer sampleTick = new DispatcherTimer();
    void TickSample(object sender, EventArgs e)
    {
        if (sample == null) return;
        if (sample.watch != null && sample.watch.Seconds == 0) sample.watch.seen = Now;
        if (sample.playing)
        {
            sample.position = (sample.position + 1) % sample.duration;
            sample.syncedAt = sample.clock.Elapsed.TotalSeconds;
        }
        sample.InvalidateVisual();
    }
    readonly DispatcherTimer playback = new DispatcherTimer();
    void Page(int id)
    {
        var scroll = Field<ScrollViewer>("PageScroll");
        if (scroll != null) scroll.ScrollToTop();
        string[] names = { "Looks", "Widgets", "Behavior" };
        string[] titles = { "Внешний вид", "Виджеты", "Поведение" };
        Field<TextBlock>("Heading").Text = titles[id];
        for (int i = 0; i < names.Length; i++)
        {
            Field<Button>("Page" + i).Tag = i == id ? "selected" : "";
            Field<StackPanel>(names[i]).Visibility = i == id ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    void StopPreview()
    {
        playback.Stop();
        sampleTick.Stop();
        if (sample == null) return;
        CompositionTarget.Rendering -= sample.Frame;
        sample.animating = false;
        Field<Grid>("Stage").Children.Remove(sample);
        sample = null; UpdateAudio();
    }
    void ChoosePreview(int id)
    {
        StopPreview();
        sampleId = id;
        for (int i = 0; i < 5; i++) Field<Button>("Demo" + i).Tag = i == id ? "selected" : "";
        if (id > 0)
        {
            sample = new Island { Width = 380, Height = 210, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
                notch = notch, dock = notch ? 1 : 0, activity = 1, title = "Afterglow",
                artist = "Midnight Radio", position = 76, duration = 204, playing = id == 1, waveLevel = 1 };
            if (id == 2) sample.watch = new Watch { left = 115, total = 120, seen = Now, name = "Таймер" };
            if (id == 3) { sample.codeEnabled = true; sample.codeStart = Now.AddSeconds(-124); }
            if (id == 4) sample.DemoShelf((Brush)prefs.Resources["Wallpaper"]);
            Field<Grid>("Stage").Children.Add(sample);
            sampleTick.Start(); UpdateAudio();
            sample.Animate();
        }
        UpdatePreview();
    }
    void UpdatePreview()
    {
        var preview = Field<System.Windows.Shapes.Rectangle>("Preview");
        preview.Visibility = sample == null ? Visibility.Visible : Visibility.Collapsed;
        if (sample == null)
        {
            preview.Width = 380 * zoom;
            preview.Height = 210 * zoom;
            preview.Fill = new VisualBrush(this) { ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 380, 210), Stretch = Stretch.Fill };
        }
        else
        {
            sample.tempo = tempo;
            sample.notch = notch;
            sample.previewZoom = zoom;
            sample.Animate();
        }
    }
    double previewZoom;
    void PlaySample()
    {
        if (sample == null) ChoosePreview(1);
        if (sampleId == 4) sample.ShowDrop(true);
        else if (sampleId == 3)
        {
            sample.codeMessage = "Готово";
            sample.codeDuration = 124;
            sample.Animate();
        }
        else sample.Toggle(true);
        playback.Stop();
        playback.Start();
    }
    void EndSample(object sender, EventArgs e)
    {
        playback.Stop();
        if (sample == null) return;
        sample.codeMessage = null;
        if (sampleId == 4) sample.ShowDrop(false);
        sample.Toggle(false);
        sample.Animate();
    }
    const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string StartupName = "IslandDesktop";

    void SyncStartup()
    {
        var control = Field<CheckBox>("Startup");
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(StartupKey))
            {
                string path = key == null ? null : key.GetValue(StartupName) as string;
                control.IsChecked = !string.IsNullOrEmpty(path);
                control.ToolTip = path;
            }
        }
        catch (Exception) { control.IsEnabled = false; }
    }

    void ChangeStartup(object sender, RoutedEventArgs args)
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(StartupKey))
            {
                if (Field<CheckBox>("Startup").IsChecked == true)
                    key.SetValue(StartupName, "\"" + Forms.Application.ExecutablePath + "\"");
                else
                    key.DeleteValue(StartupName, false);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(prefs, ex.Message, "Автозагрузка Island", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        SyncStartup();
    }

    void InitializePages()
    {
        for (int i = 0; i < 5; i++)
        {
            int id = i;
            Field<Button>("Demo" + i).Click += (s, e) => ChoosePreview(id);
            if (i < 3) Field<Button>("Page" + i).Click += (s, e) => Page(id);
        }
        playback.Interval = TimeSpan.FromMilliseconds(1800);
        playback.Tick += EndSample;
        sampleTick.Interval = TimeSpan.FromSeconds(1);
        sampleTick.Tick += TickSample;
        Field<Button>("Replay").Click += (s, e) => PlaySample();
        Field<Grid>("Stage").MouseLeftButtonDown += (s, e) => PlaySample();
        Page(0);
        ChoosePreview(hideIdle && IdlePanel && !HasFiles && dropEnabled ? 4 : 0);
        if (sampleId == 4) PlaySample();
    }
    Window prefs;
    double zoom = 1, tempo = 1;
    bool hideIdle = true, passClicks;
    bool pinned = true, mediaOn = true, clocksOn = true, binding;
    Forms.ToolStripMenuItem statusItem;
    System.Threading.EventWaitHandle settingsSignal;
    string OptionsPath { get { return config + ".prefs"; } }
    T Field<T>(string name) where T : class { return prefs.FindName(name) as T; }
    void ReadOptions()
    {
        try
        {
            var values = File.ReadAllLines(OptionsPath);
            zoom = Math.Max(75, Math.Min(140, int.Parse(values[0]))) / 100.0;
            tempo = Math.Max(50, Math.Min(150, int.Parse(values[1]))) / 100.0;
            pinned = values[2] == "1"; mediaOn = values[3] == "1"; clocksOn = values[4] == "1";
            growOnHover = values.Length < 6 || values[5] == "1";
            wheelAudio = values.Length < 7 || values[6] == "1";
            widgetChoice = values.Length < 8 ? "" : values[7];
            hideIdle = values.Length < 9 || values[8] == "1";
            passClicks = values.Length >= 10 && values[9] == "1";
            codeEnabled = values.Length >= 11 && values[10] == "1";
            dropEnabled = values.Length < 12 || values[11] == "1";
        }
        catch { }
    }
    void SaveOptions()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(config));
            File.WriteAllText(config, notch ? "notch" : "pill");
            File.WriteAllLines(OptionsPath, new[] { Math.Round(zoom * 100).ToString(), Math.Round(tempo * 100).ToString(), pinned ? "1" : "0", mediaOn ? "1" : "0", clocksOn ? "1" : "0", growOnHover ? "1" : "0", wheelAudio ? "1" : "0", widgetChoice, hideIdle ? "1" : "0", passClicks ? "1" : "0", codeEnabled ? "1" : "0", dropEnabled ? "1" : "0" });
            if (prefs != null) Field<TextBlock>("Saved").Text = "";
        }
        catch { if (prefs != null) Field<TextBlock>("Saved").Text = "Ошибка сохранения"; }
    }
    void ApplyOptions()
    {
        LayoutTransform = new ScaleTransform(zoom, zoom);
        win.Width = 380 * zoom; win.Height = 210 * zoom; win.Topmost = pinned;
        if (!mediaOn) { art = previous = null; title = key = artist = ""; playing = paused = false; duration = progress = 0; }
        if (!clocksOn) { watch = second = null; command = 0; if (Notifying) CloseNotice(); }
        ConfigureDrop();
        Position(); UpdateMouseAccess(); UpdateAudio(); Animate(); InvalidateVisual();
    }
    void SyncPanel()
    {
        if (prefs == null) return;
        binding = true;
        Field<RadioButton>("Pill").IsChecked = !notch;
        Field<RadioButton>("Cut").IsChecked = notch;
        Field<Slider>("Zoom").Value = zoom * 100; Field<Slider>("Tempo").Value = tempo * 100;
        Field<TextBlock>("ZoomValue").Text = Math.Round(zoom * 100) + " %";
        Field<TextBlock>("TempoValue").Text = tempo.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + "×";
        Field<CheckBox>("Pin").IsChecked = pinned; Field<CheckBox>("Media").IsChecked = mediaOn;
        Field<CheckBox>("Clocks").IsChecked = clocksOn; Field<CheckBox>("Coder").IsChecked = codeEnabled;
        Field<CheckBox>("HoverZoom").IsChecked = growOnHover;
        Field<CheckBox>("Wheel").IsChecked = wheelAudio;
        Field<CheckBox>("HideIdle").IsChecked = hideIdle;
        Field<CheckBox>("PassClicks").IsChecked = passClicks;
        Field<CheckBox>("DropEnabled").IsChecked = dropEnabled;
        UpdatePreview();
        binding = false;
    }
    void Commit()
    {
        if (binding) return;
        ApplyOptions(); SaveOptions(); SyncPanel();
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    void ShowPanel()
    {
        if (prefs != null) { prefs.WindowState = WindowState.Normal; prefs.Activate(); return; }
        CreatePanel();
        ScanCode();
        prefs.Show(); prefs.Activate();
    }
    void CreatePanel()
    {
        using (var f = typeof(Island).Assembly.GetManifestResourceStream("Settings.xaml"))
            prefs = (Window)System.Windows.Markup.XamlReader.Load(f);
        using (var stream = typeof(Island).Assembly.GetManifestResourceStream("Island.ico"))
        {
            var icons = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var logo = icons.Frames[icons.Frames.Count - 1];
            Field<Image>("Brand").Source = logo;
            prefs.Icon = icons.Frames[0];
        }
        bool dark = false;
        try
        {
            dark = Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1)) == 0;
        }
        catch (System.Security.SecurityException) { }
        if (dark)
        {
            prefs.Resources["Text"] = B("F4F4F4");
            prefs.Resources["Paper"] = B("202020");
            prefs.Resources["Desk"] = B("25272D");
            prefs.Resources["Card"] = B("2C2C2C");
            prefs.Resources["Selected"] = B("393C44");
            prefs.Resources["Subtle"] = B("C2C2C2");
            prefs.Resources["Rail"] = B("A2A2A2");
            prefs.Resources["Rule"] = B("414141");
            prefs.Resources["Hover"] = B("353535");
            prefs.SourceInitialized += (s, e) =>
            {
                int useDark = 1;
                DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(prefs).Handle, 20, ref useDark, 4);
            };
        }
        prefs.MaxHeight = SystemParameters.WorkArea.Height - 20;
        prefs.MaxWidth = SystemParameters.WorkArea.Width - 16;
        if (prefs.Width > prefs.MaxWidth)
        {
            double ratio = prefs.MaxWidth / prefs.Width;
            ((FrameworkElement)prefs.Content).LayoutTransform = new ScaleTransform(ratio, ratio);
        }
        prefs.Closed += (s, e) => { StopPreview(); sampleTick.Tick -= TickSample; playback.Tick -= EndSample; prefs = null; };
        prefs.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) prefs.Close(); };
        Field<RadioButton>("Pill").Click += (s, e) => { notch = false; Commit(); };
        Field<RadioButton>("Cut").Click += (s, e) => { notch = true; Commit(); };
        Field<Button>("Defaults").Click += (s, e) => { zoom = tempo = 1; widgetChoice = ""; notch = false; growOnHover = wheelAudio = pinned = mediaOn = clocksOn = dropEnabled = true; hideIdle = true; passClicks = false; statusItem.Checked = false; Commit(); };
        Field<Slider>("Zoom").ValueChanged += (s, e) => { if (!binding) { zoom = e.NewValue / 100; Commit(); } };
        Field<Slider>("Tempo").ValueChanged += (s, e) => { if (!binding) { tempo = e.NewValue / 100; Commit(); } };
        foreach (string id in new[] { "Pin", "Media", "Clocks", "Coder", "HoverZoom", "Wheel", "HideIdle", "PassClicks", "DropEnabled" })
        {
            Field<CheckBox>(id).Click += (s, e) =>
            {
                growOnHover = Field<CheckBox>("HoverZoom").IsChecked == true;
                wheelAudio = Field<CheckBox>("Wheel").IsChecked == true;
                hideIdle = Field<CheckBox>("HideIdle").IsChecked == true;
                passClicks = Field<CheckBox>("PassClicks").IsChecked == true;
                dropEnabled = Field<CheckBox>("DropEnabled").IsChecked == true;
                pinned = Field<CheckBox>("Pin").IsChecked == true;
                mediaOn = Field<CheckBox>("Media").IsChecked == true;
                clocksOn = Field<CheckBox>("Clocks").IsChecked == true;
                statusItem.Checked = Field<CheckBox>("Coder").IsChecked == true; Commit();
            };
        }
        Field<CheckBox>("Startup").Click += ChangeStartup;
        prefs.Activated += (s, e) => SyncStartup();
        SyncStartup();
        Field<Button>("AgentFolder").Click += (s, e) => OpenAgentFolder();
        Field<Button>("WidgetFolder").Click += (s, e) => OpenWidgetFolder();
        Field<Button>("NewWidget").Click += (s, e) => CreateExampleWidget();
        Field<ComboBox>("CustomPicker").SelectionChanged += (s, e) =>
        {
            var id = Field<ComboBox>("CustomPicker").SelectedValue as string;
            if (binding || id == null) return;
            widgetChoice = id;
            SaveOptions();
            ScanCode();
        };
        InitializePages();
        SyncPanel();
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
    IntPtr Anchor(IntPtr hwnd, int message, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (message == 0x46 && lp != IntPtr.Zero)
        {
            int offset = 2 * IntPtr.Size;
            int flags = Marshal.ReadInt32(lp, offset + 16);
            if ((flags & 2) == 0 && !win.Dispatcher.HasShutdownStarted)
            {
                Marshal.WriteInt32(lp, offset + 4, 0);
            }
        }
        return IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential)] struct BoundsPx { public int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out BoundsPx rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    IntPtr overlay;
    void UpdateMouseAccess()
    {
        if (overlay == IntPtr.Zero) return;
        const int Transparent = 0x20, ExtendedStyle = -20;
        int style = GetWindowLong(overlay, ExtendedStyle);
        int desired = passClicks || (hideIdle && IdlePanel && !DropVisible) ? style | Transparent : style & ~Transparent;
        if (desired != style) SetWindowLong(overlay, ExtendedStyle, desired);
    }
    void KeepAbove()
    {
        if (hideIdle && IdlePanel && !DropVisible) return;
        if (!pinned || overlay == IntPtr.Zero || !win.IsVisible || win.WindowState == WindowState.Minimized) return;
        BoundsPx area;
        if (!GetWindowRect(overlay, out area)) return;
        int width = area.right - area.left;
        double wide = Clamp(Math.Max(expand, dropWide));
        area.bottom = area.top + (int)Math.Ceiling(width * (52 + 143 * wide) / 380);
        int inset = (int)(width * (DropVisible ? .04 : .15) * (1 - wide));
        area.left += inset; area.right -= inset;
        bool lift = (GetWindowLong(overlay, -20) & 8) == 0;
        IntPtr other = overlay;
        for (int i = 0; !lift && i < 96; i++)
        {
            other = GetWindow(other, 3);
            if (other == IntPtr.Zero || other == overlay) break;
            if (!IsWindowVisible(other) || IsIconic(other)) continue;
            BoundsPx r;
            if (GetWindowRect(other, out r) && r.left < area.right && r.right > area.left && r.top < area.bottom && r.bottom > area.top) lift = true;
        }
        if (lift) SetWindowPos(overlay, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
    }
    void Position()
    {
        win.Left = (SystemParameters.PrimaryScreenWidth - 380 * zoom) / 2; win.Top = 0;
        var handle = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        if (handle != IntPtr.Zero)
        {
            double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX;
            SetWindowPos(handle, new IntPtr(pinned ? -1 : -2), (GetSystemMetrics(0) - (int)Math.Round(380 * zoom * dpi)) / 2, 0, 0, 0, 0x11);
        }
    }
    void Run(bool settings)
    {
        win = new Window { Title = "Island", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, Width = 380, Height = 210, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Content = this };
        win.SourceInitialized += (s, e) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            var source = System.Windows.Interop.HwndSource.FromHwnd(h);
            overlay = h;
            source.AddHook(Anchor);
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80);
        };
        Cursor = Cursors.Hand; Position();
        {
            using (var stream = typeof(Island).Assembly.GetManifestResourceStream("Island.ico"))
                tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "Island", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            try { notch = File.ReadAllText(config) == "notch"; } catch { }
            dock = notch ? 1 : 0; ReadOptions(); ApplyOptions();
            var pill = new Forms.ToolStripMenuItem("Dynamic Island");
            var cut = new Forms.ToolStripMenuItem("Notch");
            Action<bool> mode = v =>
            {
                notch = v; Commit();
            };
            pill.Click += (s, e) => mode(false); cut.Click += (s, e) => mode(true);
            menu.Opening += (s, e) => { pill.Checked = !notch; cut.Checked = notch; };
            menu.Items.Add("Настройки…", null, (s, e) => ShowPanel());
            var files = menu.Items.Add("Drop Island", null, (s, e) => { win.Show(); ShowDrop(true); });
            menu.Opening += (s, e) => { files.Available = AllowDrop; files.Text = "Drop Island · " + shelf.Items.Count; };
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(pill); menu.Items.Add(cut);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Открыть Codex", null, (s, e) => OpenCode());
            var codeItem = new Forms.ToolStripMenuItem("Статус Codex") { CheckOnClick = true, Checked = codeEnabled };
            statusItem = codeItem; codeEnabled = codeItem.Checked;
            codeItem.CheckedChanged += (s, e) =>
            {
                codeEnabled = codeItem.Checked; boot = Now; codeStart = DateTime.MinValue; if (codeMessage != null) CloseCode(); Animate(); InvalidateVisual(); SyncPanel();
                SaveOptions();
            };
            menu.Items.Add(codeItem);
            menu.Items.Add("Часы Windows", null, (s, e) => System.Diagnostics.Process.Start("ms-clock:timer"));
            var playerItem = menu.Items.Add("Плеер", null, (s, e) => { CloseCode(); musicView = true; timerMode = false; win.Show(); Toggle(true); leave = Now.AddSeconds(4); });
            menu.Opening += (s, e) => playerItem.Available = HasTrack;
            menu.Items.Add("Таймер Island", null, (s, e) => { CloseCode(); musicView = true; timerMode = true; win.Show(); Toggle(true); leave = Now.AddSeconds(4); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            var clicks = menu.Items.Add("Пропускать клики", null, (s, e) => { passClicks = !passClicks; Commit(); }) as Forms.ToolStripMenuItem;
            menu.Opening += (s, e) => clicks.Checked = passClicks;
            menu.Items.Add("Показать / скрыть", null, (s, e) => { if (win.IsVisible) win.Hide(); else { Position(); win.Show(); } });
            menu.Items.Add("Выход", null, (s, e) => win.Close());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowPanel();
            MouseRightButtonUp += (s, e) => menu.Show(Forms.Cursor.Position);
            var pin = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            pin.Tick += (s, e) => { UpdateMouseAccess(); if (!menu.Visible) KeepAbove(); };
            pin.Start();
            win.IsVisibleChanged += (s, e) => UpdateAudio();
            win.Closed += (s, e) => { spectrum.Close(); if (prefs != null) prefs.Close(); pin.Stop(); overlay = IntPtr.Zero; tray.Visible = false; tray.Icon.Dispose(); tray.Dispose(); };
        }
        tick.Interval = TimeSpan.FromMilliseconds(100); tick.Tick += (s, e) => Update(); tick.Start();
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        poll.Tick += (s, e) =>
        {
            if (win.IsVisible && PointToScreen(new Point(0, 0)).Y != 0) Position();
            Refresh(); Scan(); ScanCode();
        }; poll.Start();
        win.Loaded += (s, e) =>
        {
            Position(); UpdateMouseAccess(); Refresh(); ScanCode();
            bool firstRun = !File.Exists(OptionsPath);
            if (firstRun) SaveOptions();
            if (settings || firstRun) ShowPanel();
        };
        new Application().Run(win);
    }
    [STAThread]
    static void Main(string[] args)
    {

        bool first;
        using (var m = new System.Threading.Mutex(true, "IslandDesktop13", out first))
        {
            using (var signal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, "IslandSettingsV2"))
            {
                if (!first) { signal.Set(); return; }
                try { new Island { settingsSignal = signal }.Run(Array.IndexOf(args, "--settings") >= 0); } catch (Exception e) { MessageBox.Show(e.Message, "Island"); }
            }
        }
    }
}
