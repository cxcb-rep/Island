using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

partial class Island
{
    readonly DropShelf shelf = new DropShelf();
    const int PageSize = 4;
    bool dropEnabled = true, dropOpen, dropArmed, dropReceiving, sending;
    int dropPage, hotFile = -1;
    double dropMix, dropV, dropWide, wideV, receive, receiveV, unfold = 1, lift, liftV;
    string dropHint;
    DateTime foldAt, hintUntil;
    Point dragStart;
    DropShelf.Item dragItem;
    bool dragPending;

    bool HasFiles { get { return shelf.Items.Count != 0; } }
    bool DropVisible { get { return dropArmed || dropReceiving || dropOpen || dropMix > 0 || (AllowDrop && HasFiles); } }
    bool MainShelf { get { return dropReceiving || dropOpen || (AllowDrop && HasFiles && IdlePanel); } }
    bool SideShelf { get { return AllowDrop && HasFiles && !IdlePanel && !open && expand < .05 && !Notifying && !alarm && !CodeDone; } }
    int LastPage { get { return Math.Max(0, (shelf.Items.Count - 1) / PageSize); } }
    int PageCount { get { return Math.Min(PageSize, shelf.Items.Count - dropPage * PageSize); } }
    double DropTop { get { return 10 * (1 - Clamp(dock)); } }

    void ConfigureDrop()
    {
        VerticalAlignment = VerticalAlignment.Top;
        Height = 210;
        AllowDrop = dropEnabled && !passClicks;
        if (AllowDrop) return;
        dropArmed = dropReceiving = dropOpen = false;
        HoverFile(-1);
        if (!dropEnabled) { shelf.Items.Clear(); dropPage = 0; }
        CancelPress();
    }

    // Layered windows with no painted pixels get no OLE DragEnter. Only arm
    // a near-transparent target while dragging towards the top of the screen.
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    void UpdateDrop()
    {
        bool arm = false;
        if (AllowDrop && win.IsVisible && !sending && !dragPending &&
            GetAsyncKeyState(SystemParameters.SwapButtons ? 2 : 1) < 0)
        {
            var cursor = Forms.Cursor.Position;
            BoundsPx b;
            if (GetWindowRect(overlay, out b))
                arm = cursor.Y >= b.top && cursor.Y < b.bottom + 80 &&
                    cursor.X >= b.left - 100 && cursor.X <= b.right + 100;
        }
        if (arm != dropArmed)
        {
            dropArmed = arm;
            UpdateMouseAccess();
            InvalidateVisual();
        }
        if (dropHint != null && Now >= hintUntil) { dropHint = null; InvalidateVisual(); }
        if (dropOpen && !dropReceiving && !dragPending && !sending &&
            (alarm || Notifying || (!IsMouseOver && Now >= foldAt))) ShowDrop(false);
        if (dropMix != (MainShelf ? 1 : 0)) Animate();
    }

    void ShowDrop(bool show)
    {
        if (show && !AllowDrop) return;
        if (show) Toggle(false);
        dropOpen = show;
        HoverFile(-1);
        foldAt = Now.AddSeconds(2.5);
        Animate(); InvalidateVisual();
    }

    void LeaveDrop()
    {
        HoverFile(-1);
        foldAt = Now.AddMilliseconds(1000);
    }

    void HoverFile(int index)
    {
        if (index == hotFile) return;
        hotFile = index;
        ToolTip = index >= 0 ? shelf.Items[dropPage * PageSize + index].Name : null;
        lift = 0; liftV = 0; Animate();
    }

    void Hint(string text)
    {
        dropHint = text;
        hintUntil = Now.AddSeconds(2.4);
        foldAt = hintUntil;
        InvalidateVisual();
    }

    bool DropStep(double dt)
    {
        double target = MainShelf ? 1 : 0, wide = dropOpen || dropReceiving ? 1 : 0;
        double incoming = dropReceiving || (dropOpen && !HasFiles) ? 1 : 0;
        double raised = hotFile >= 0 ? 1 : 0;
        Spring(ref dropMix, ref dropV, target, dt, 490, 40);
        Spring(ref dropWide, ref wideV, wide, dt, 328, 26);
        Spring(ref receive, ref receiveV, incoming, dt, 382, 33);
        Spring(ref lift, ref liftV, raised, dt, 440, 32);
        unfold = Clamp(unfold + dt * 2.4);
        bool moving = dropReceiving || unfold < 1 || dropMix != target || dropWide != wide ||
            receive != incoming || lift != raised;
        foreach (var item in shelf.Items)
            if (item.Preview != null && item.Fade < 1)
            {
                item.Fade = Clamp(item.Fade + dt * 6);
                moving |= item.Fade < 1;
            }
        return moving;
    }

    bool Accepts(DragEventArgs e)
    {
        if (!AllowDrop || sending || (e.AllowedEffects & DragDropEffects.Copy) == 0) return false;
        try { return e.Data.GetDataPresent(DataFormats.FileDrop, false); }
        catch (ExternalException) { return false; }
    }

    protected override void OnDragEnter(DragEventArgs e) { OnDragOver(e); }
    protected override void OnDragOver(DragEventArgs e)
    {
        bool next = Accepts(e);
        if (next != dropReceiving)
        {
            dropReceiving = next;
            dropHint = null;
            Animate();
        }
        e.Effects = next && shelf.Items.Count < DropShelf.Capacity ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        dropReceiving = false;
        foldAt = Now.AddSeconds(1);
        Animate();
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        dropArmed = dropReceiving = false;
        Animate(); InvalidateVisual();
        if (!Accepts(e)) return;
        string[] files;
        try { files = e.Data.GetData(DataFormats.FileDrop, false) as string[]; }
        catch (ExternalException) { files = null; }
        int count = shelf.Add(files);
        if (count > 0)
        {
            e.Effects = DragDropEffects.Copy;
            dropPage = 0; unfold = 0;
            for (int i = 0; i < count; i++)
            {
                var item = shelf.Items[i];
                if (!item.IsFolder)
                    DropThumbnails.Load(item.Path, image =>
                    {
                        if (image == null || !shelf.Items.Contains(item)) return;
                        item.Preview = image;
                        Animate();
                    });
            }
        }
        ShowDrop(true);
        if (count == 0 || (files != null && count < files.Length))
            Hint(shelf.Items.Count >= DropShelf.Capacity ? "Лимит — 24 объекта" :
                HasFiles ? "Повторы и недоступные файлы пропущены" : "Нужны локальные файлы или папки");
    }

    void TurnPage(int delta)
    {
        int next = Math.Max(0, Math.Min(LastPage, dropPage + delta));
        if (next == dropPage) return;
        dropPage = next; unfold = .25; HoverFile(-1); dropHint = null;
        Animate();
    }

    void RemoveDrop(DropShelf.Item item)
    {
        if (item == null) shelf.Items.Clear();
        else shelf.Items.Remove(item);
        dropPage = Math.Min(dropPage, LastPage);
        HoverFile(-1); dropHint = null;
        if (!HasFiles) ShowDrop(false);
        else { unfold = .4; Animate(); }
    }

    // Coordinates shared by the renderer and the input handlers.
    double TileX(int i) { return 190 + (i - (PageCount - 1) * .5) * 80; }
    int FileAt(Point p)
    {
        if (!dropOpen || dropWide < .9 || p.Y < 39 || p.Y > 134) return -1;
        for (int i = 0; i < PageCount; i++)
            if (Math.Abs(p.X - TileX(i)) <= 38) return i;
        return -1;
    }

    bool DropPress(Point p)
    {
        if (!AllowDrop || sending) return false;
        if (!dropOpen && !MainShelf && (!SideShelf || !sideFileBounds.Contains(p))) return false;
        p.Y -= DropTop;
        if (!dropOpen)
        {
            if (!HasFiles) return false;
            // Drag the whole collapsed stack, or click to unfold it.
            dragItem = null;
        }
        else
        {
            if (dropWide < .85) return true;
            if (dropHint != null && p.Y >= 134) return true;
            if (!HasFiles || (p.Y < 42 && p.X >= 310)) { ShowDrop(false); return true; }
            if (p.Y < 42 && p.X >= 237) { RemoveDrop(null); return true; }
            int index = FileAt(p);
            if (index >= 0)
            {
                dragItem = shelf.Items[dropPage * PageSize + index];
                if (hotFile == index && lift > .4 && Math.Abs(p.Y - 52) <= 11 && Math.Abs(p.X - TileX(index) - 26) <= 11)
                {
                    RemoveDrop(dragItem); dragItem = null; return true;
                }
            }
            else if (p.Y >= 138 && p.Y <= 176 && LastPage > 0 && p.X >= 240)
            {
                if (p.X <= 275 || p.X >= 312) TurnPage(p.X < 290 ? -1 : 1);
                return true;
            }
            else if (p.Y >= 138 && p.Y <= 176 && shelf.Items.Count > 1 && p.X >= ActionX && p.X <= ActionX + 158)
                dragItem = null;
            else { ShowDrop(false); return true; }
        }
        dragStart = p;
        dragPending = CaptureMouse();
        return true;
    }

    void CancelPress()
    {
        dragPending = false;
        dragItem = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        dragPending = false; dragItem = null;
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!dragPending) return;
        CancelPress();
        if (!dropOpen) ShowDrop(true);
        e.Handled = true;
    }

    bool DropMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        p.Y -= DropTop;
        if (!dragPending)
        {
            HoverFile(FileAt(p));
            return dropOpen;
        }
        if (e.LeftButton != MouseButtonState.Pressed) { CancelPress(); return true; }
        if (Math.Abs(p.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return true;
        var selectedFile = dragItem;
        CancelPress();
        SendDrop(selectedFile, (data, effects) => DragWithPreview(selectedFile, data, effects));
        return true;
    }

    // A small, click-through drag image follows the pointer without activating
    // the overlay or intercepting the destination application's drop.
    DragDropEffects DragWithPreview(DropShelf.Item only, IDataObject data, DragDropEffects effects)
    {
        var drawing = new DrawingGroup();
        using (var d = drawing.Open())
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 94, 80));
            if (only != null) FileArt(d, only, 45, 40, 56, -5);
            else DrawStack(d, 45, 40, 51);
            int n = ((string[])data.GetData(DataFormats.FileDrop)).Length;
            if (n > 1)
            {
                d.DrawEllipse(blueButton, rim, new Point(78, 15), 12, 12);
                Label(d, n.ToString(), 66, 15, 12, white, 24, true, true);
            }
        }
        var ghost = new Window {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            IsHitTestVisible = false, Topmost = true, Opacity = .92, Width = 94, Height = 80,
            Content = new System.Windows.Controls.Image { Source = new DrawingImage(drawing) }
        };
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(ghost).EnsureHandle();
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x20 | 0x80 | 0x08000000);
        GiveFeedbackEventHandler follow = (s, e) =>
        {
            var pt = Forms.Cursor.Position;
            SetWindowPos(hwnd, IntPtr.Zero, pt.X + 8, pt.Y + 10, 0, 0, 0x15);
        };
        try
        {
            follow(this, null);
            ghost.Show();
            GiveFeedback += follow;
            return DragDrop.DoDragDrop(this, data, effects);
        }
        finally { GiveFeedback -= follow; ghost.Close(); }
    }

    void SendDrop(DropShelf.Item only, Func<IDataObject, DragDropEffects, DragDropEffects> send)
    {
        string[] files = shelf.TakePaths(only);
        dropPage = Math.Min(dropPage, LastPage);
        if (files.Length == 0)
        {
            ShowDrop(true); Hint("Файл больше не доступен");
            return;
        }
        sending = true;
        ShowDrop(false);
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, files, false);
            // Never advertise Move. A cancelled drag leaves the stack untouched.
            if (send(data, DragDropEffects.Copy) == DragDropEffects.Copy)
                shelf.Items.RemoveAll(item => Array.IndexOf(files, item.Path) >= 0);
        }
        catch (ExternalException) { Hint("Не удалось передать файлы"); }
        finally
        {
            sending = false;
            dropPage = Math.Min(dropPage, LastPage);
            ShowDrop(HasFiles);
        }
    }

    void DemoShelf(Brush wallpaper)
    {
        AllowDrop = true;
        var image = new DrawingVisual();
        using (var d = image.RenderOpen()) d.DrawRectangle(wallpaper, null, new Rect(0, 0, 160, 160));
        var photo = new RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32);
        photo.Render(image); photo.Freeze();
        shelf.Items.Add(new DropShelf.Item { Name = "Волны.jpg", Preview = photo, Fade = 1 });
        foreach (string name in new[] { "Билеты.pdf", "Фото", "Проект.zip" })
            shelf.Items.Add(new DropShelf.Item { Name = name, IsFolder = name == "Фото" });
        dropMix = 1;
    }
}
