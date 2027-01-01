using System;
using System.IO;
using System.Windows;
using System.Windows.Media;

partial class Island
{
    static LinearGradientBrush Gradient(string from, string to)
    {
        var b = new LinearGradientBrush(B(from).Color, B(to).Color, 90);
        b.Freeze();
        return b;
    }

    static readonly Brush glass = Gradient("17191F", "040406");
    static readonly Brush dropBlue = Gradient("75D4FF", "2784FF");
    static readonly Brush blueButton = Gradient("1F85FF", "0863E7");
    static readonly Brush folderBlue = Gradient("86DEFF", "2789F2");
    static readonly Brush paperWhite = Gradient("FFFFFF", "D4DBE9");
    static readonly Pen rim = new Pen(B("4DFFFFFF"), .8);
    static readonly Pen fileEdge = new Pen(B("60FFFFFF"), 1);
    static readonly Geometry pageShape = Geometry.Parse("M 15,3 L 39,3 56,20 56,54 Q 56,61 49,61 L 15,61 Q 8,61 8,54 L 8,10 Q 8,3 15,3 Z");
    static readonly Geometry corner = Geometry.Parse("M 39,3 L 39,14 Q 39,20 45,20 L 56,20 Z");
    static readonly Geometry folderShape = Geometry.Parse("M 2,17 Q 2,11 8,11 H 24 Q 27,11 30,15 L 33,18 H 56 Q 62,18 62,24 V 50 Q 62,56 56,56 H 8 Q 2,56 2,50 Z");
    static readonly Geometry trayIcon = Geometry.Parse("M -10,1 V 6 Q -10,9 -7,9 H 7 Q 10,9 10,6 V 1 M -5,-2 L 0,3 5,-2 M 0,3 V -10");
    static readonly Geometry layersIcon = Geometry.Parse("M -7,-3 L 0,-7 7,-3 0,1 Z M -7,1 L 0,5 7,1 M -7,5 L 0,9 7,5");
    static readonly Geometry chevron = Geometry.Parse("M -5,-2 L 0,3 5,-2");
    static readonly Geometry cross = Geometry.Parse("M -3,-3 L 3,3 M -3,3 L 3,-3");
    static readonly Geometry arrowDown = Geometry.Parse("M -6,0 L 0,6 6,0 M 0,6 V -9");
    static readonly Geometry landingTray = Geometry.Parse("M -16,1 L -12,-8 Q -11,-10 -9,-10 M 9,-10 Q 11,-10 12,-8 L 16,1 V 9 Q 16,13 12,13 H -12 Q -16,13 -16,9 V 1 H -7 Q -6,6 0,6 Q 6,6 7,1 H 16");

    void Symbol(DrawingContext d, Geometry path, Brush color, double x, double y, double scale, double angle = 0)
    {
        var matrix = Matrix.Identity;
        matrix.Scale(scale, scale); matrix.Rotate(angle); matrix.Translate(x, y);
        d.PushTransform(new MatrixTransform(matrix));
        d.DrawGeometry(null, new Pen(color, 1.85) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, path);
        d.Pop();
    }

    void FileArt(DrawingContext d, DropShelf.Item file, double cx, double cy, double size, double angle)
    {
        var m = Matrix.Identity;
        m.Translate(-32, -32); m.Scale(size / 64, size / 64); m.Rotate(angle); m.Translate(cx, cy);
        d.PushTransform(new MatrixTransform(m));
        if (file.IsFolder)
        {
            d.DrawGeometry(B("288CEF"), null, folderShape);
            Box(d, B("E3F3FF"), 5, 20, 54, 19, 3);
            d.DrawRoundedRectangle(folderBlue, fileEdge, new Rect(2, 23, 60, 34), 6, 6);
        }
        else if (file.Preview != null)
        {
            double t = Smooth(file.Fade);
            var rect = new Rect(0, 0, 64, 64);
            var clip = new RectangleGeometry(rect, 12, 12);
            d.DrawGeometry(tile, null, clip);
            d.PushClip(clip); d.PushOpacity(t);
            var img = file.Preview;
            double s = 64 * (1.10 - .1 * t) / Math.Min(img.PixelWidth, img.PixelHeight);
            double w = img.PixelWidth * s, h = img.PixelHeight * s;
            d.DrawImage(img, new Rect(32 - w / 2, 32 - h / 2, w, h));
            d.Pop(); d.Pop();
            d.DrawGeometry(null, fileEdge, clip);
        }
        else
        {
            string ext = Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
            Brush ink;
            switch (ext)
            {
                case "PDF": case "PPT": case "PPTX": ink = B("F0454D"); break;
                case "CSV": case "XLS": case "XLSX": ink = B("16AB72"); break;
                case "ZIP": case "7Z": case "RAR": ink = B("E48A17"); break;
                case "MP3": case "WAV": case "FLAC": ink = B("EB477B"); break;
                case "MP4": case "AVI": case "MOV": case "MKV": ink = B("8954EC"); break;
                default: ink = B("2985F6"); break;
            }
            d.DrawGeometry(paperWhite, null, pageShape);
            d.DrawGeometry(B("B2BDD0"), null, corner);
            Box(d, B("ADB7C7"), 16, 18, 14, 2.6, 1.3);
            Box(d, B("C1C9D7"), 16, 24, 24, 2.6, 1.3);
            Box(d, ink, 4, 33, 49, 20, 4.5);
            if (size > 18) Label(d, ext.Length == 0 ? "FILE" : ext, 5, 43, ext.Length > 3 ? 10 : 12, white, 47, true, true);
        }
        d.Pop();
    }

    void DrawStack(DrawingContext d, double cx, double cy, double size)
    {
        int n = Math.Min(shelf.Items.Count, 3);
        for (int i = n - 1; i >= 0; i--)
        {
            double offset = i - (n - 1) * .5;
            FileArt(d, shelf.Items[i], cx + offset * size * .29, cy - offset * 1.5, size, offset * 12);
        }
    }

    void DrawSideFiles(DrawingContext d, double left, double y, double width, double height, double join)
    {
        // Dynamic Island keeps its detached bubble. In Notch mode the thumbnails
        // and count share the same silhouette as the other activities.
        double cy = y + height / 2;
        var bubble = new Rect(318, y, 38, 38);
        var slot = new Rect(left + compactShift, y, width, height);
        if (SideShelf) sideFileBounds = join < .5 ? bubble : slot;
        int count = shelf.Items.Count;
        if (join < 1)
        {
            d.PushOpacity(1 - Smooth(join));
            d.DrawEllipse(glass, edge, new Point(337, y + 19), 19, 19);
            DrawStack(d, 337, y + 19, 21);
            if (count > 1)
            {
                d.DrawEllipse(blueButton, null, new Point(351, y + 7), 8, 8);
                Label(d, count.ToString(), 343, y + 7, 9, white, 16, true, true);
            }
            d.Pop();
        }
        if (join > 0)
        {
            d.PushOpacity(Smooth(join));
            Box(d, B("343438"), left, cy - 9, 1, 18, .5);
            DrawStack(d, left + 22, cy, count > 1 ? 20 : 23);
            if (count > 1) Label(d, count.ToString(), left + 40, cy, 13, B("B7D9FF"), 18, true, true);
            d.Pop();
        }
    }

    void DrawDrop(DrawingContext d)
    {
        // Keep the original hit area during the transition from the full shelf
        // to the smaller receiving capsule. Otherwise OLE can repeatedly leave.
        if (dropArmed || dropReceiving)
            d.DrawRectangle(B("01000000"), null, dropReceiving ? new Rect(3, 0, 374, 204) : new Rect(40, 0, 300, 74));

        double y = DropTop, t = Clamp(dropMix);
        if (t == 0) return;

        double e = Clamp(dropWide), r = Clamp(receive);
        double w = Blend(151 + 8 * hover, 352 - 50 * r, dropWide);
        double h = Blend(41 + 2 * hover, 184 - 76 * r, dropWide);
        double baseWidth = compactWidth > 0 ? compactWidth : IdlePanel && hideIdle ? 88 : 184;
        if (!IdlePanel && compactWidth > 0)
            w = Blend(baseWidth, 352 - 50 * r, dropWide);
        w = Blend(baseWidth, w, t);
        h = Blend(IdlePanel && hideIdle ? 18 : 37, h, t);
        double x = 190 - w / 2;
        var shape = Shape(x, y, w, h, Math.Min(h / 2, 21 + e * 13));
        d.PushOpacity(Smooth(t / .42));
        d.DrawGeometry(glass, rim, shape);
        d.PushClip(shape);
        d.PushTransform(new TranslateTransform(0, y));

        if (r > 0)
        {
            d.PushOpacity(Smooth(r));
            double beat = Math.Sin(clock.Elapsed.TotalSeconds * 4.4);
            var halo = new RadialGradientBrush(Color.FromArgb(102, 18, 125, 255), Colors.Transparent);
            d.DrawEllipse(halo, null, new Point(190, 14), 155, 88 + 7 * beat);
            Symbol(d, landingTray, dropBlue, 190, 31, 1.03);
            Symbol(d, arrowDown, white, 190, 22 + beat * 2, 1.16);
            bool full = shelf.Items.Count == DropShelf.Capacity;
            Label(d, full ? "Полка заполнена" : dropReceiving ? "Отпустите файлы" : "Drop Island", 50, 65, 16, white, 280, true, true);
            Label(d, dropHint ?? (full ? "Уберите часть файлов" : dropReceiving ? "Оригиналы останутся на месте" : "Перетащите сюда файлы или папки"),
                50, 86, 12.5, B("B1BDD1"), 280, true);
            d.Pop();
        }
        if (HasFiles && e < .66 && IdlePanel)
        {
            d.PushOpacity(1 - Smooth(e / .66));
            DrawStack(d, x + 28, h / 2, 24);
            int n = shelf.Items.Count;
            string number = n + (n == 1 || n == 21 ? " файл" : (n >= 2 && n <= 4 || n > 21) ? " файла" : " файлов");
            Label(d, number, 158, h / 2, 13, white, 74, true, true);
            Symbol(d, chevron, B("99AECA"), 190 + w / 2 - 21, h / 2, .86);
            d.Pop();
        }
        if (HasFiles && e > .28 && r < 1)
        {
            d.PushOpacity(Smooth((e - .37) / .54) * (1 - Smooth(r)));
            double fit = Math.Min(1, w / 352);
            d.PushTransform(new ScaleTransform(fit, fit, 190, 0));
            d.PushTransform(new TranslateTransform(0, (dropWide - 1) * 14));
            DrawFiles(d, e);
            d.Pop(); d.Pop(); d.Pop();
        }
        d.Pop(); d.Pop();
        if (r > 0)
        {
            d.PushOpacity(r * .84);
            d.DrawGeometry(null, new Pen(dropBlue, 1.5), shape);
            d.Pop();
        }
        d.Pop();
    }

    double ActionX { get { return LastPage > 0 ? 36 : 111; } }

    void DrawFiles(DrawingContext d, double e)
    {
        Symbol(d, trayIcon, B("65B6FF"), 46, 25, .83);
        Label(d, "Drop Island", 63, 25, 15, white, 90, false, true);
        Box(d, B("32353C"), 155, 15.5, 26, 19, 9.5);
        Label(d, shelf.Items.Count.ToString(), 155, 25, 11.5, B("E0E4EB"), 26, true, true);
        Label(d, "Очистить", 238, 25, 12.5, B("8CC7FF"), 70, true);
        d.DrawEllipse(B("2D3036"), null, new Point(337, 25), 12, 12);
        Symbol(d, chevron, white, 337, 25, .82, 180);

        for (int i = 0; i < PageCount; i++)
        {
            var file = shelf.Items[dropPage * PageSize + i];
            double phase = Clamp((unfold - i * .092) / .72);
            double progress = Smooth(phase) * Smooth((e - .27) / .73);
            double up = hotFile == i ? lift : 0;
            double cx = Blend(190, TileX(i), progress);
            double cy = 80 - (1 - progress) * 27 - 3 * up;
            double size = 62 * (.52 + .48 * progress + .075 * Math.Sin(phase * Math.PI) + .065 * up);
            d.PushOpacity(Clamp(progress * 2));
            FileArt(d, file, cx, cy, size, (i - 1.5) * (1 - progress) * 13);
            Label(d, file.Name, cx - 37, 124, 11.5, up > 0 ? white : B("D8DBE4"), 74, true);
            if (up > 0)
            {
                d.PushOpacity(Clamp(up));
                d.DrawEllipse(B("34353B"), rim, new Point(cx + 26, 52), 10, 10);
                Symbol(d, cross, white, cx + 26, 52, 1);
                d.Pop();
            }
            d.Pop();
        }
        if (dropHint != null)
        {
            Label(d, dropHint, 30, 157, 12, B("FFCB83"), 320, true);
            return;
        }
        if (shelf.Items.Count > 1)
        {
            Box(d, blueButton, ActionX, 141, 158, 32, 16);
            Symbol(d, layersIcon, white, ActionX + 22, 156, .9);
            Label(d, "Перетащить все", ActionX + 35, 157, 12.8, white, 110, true, true);
        }
        else Label(d, "Потяните за миниатюру", 60, 157, 12.5, muted, 260, true);
        if (LastPage == 0) return;
        Symbol(d, chevron, dropPage == 0 ? B("53565C") : white, 259, 157, 1, 90);
        Label(d, (dropPage + 1) + " / " + (LastPage + 1), 273, 157, 12, muted, 44, true, true);
        Symbol(d, chevron, dropPage == LastPage ? B("53565C") : white, 331, 157, 1, -90);
    }
}
