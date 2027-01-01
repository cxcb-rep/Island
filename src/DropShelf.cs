using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;

internal sealed class DropShelf
{
    public const int Capacity = 24;
    public sealed class Item
    {
        public string Path, Name;
        public bool IsFolder;
        public BitmapSource Preview { get; set; }
        public double Fade { get; set; }
    }
    public readonly List<Item> Items = new List<Item>();

    // A file drop can originate outside Explorer. Reject remote paths and
    // device namespaces before probing the file system.
    internal static Item Inspect(string raw, out bool missing)
    {
        missing = false;
        if (string.IsNullOrEmpty(raw) || raw.Length < 4 || raw.Length > 32767 ||
            raw[1] != ':' || (raw[2] != '\\' && raw[2] != '/') || raw.IndexOf(':', 2) >= 0)
            return null;
        try
        {
            var drive = new DriveInfo(raw.Substring(0, 1)).DriveType;
            if (drive != DriveType.Fixed && drive != DriveType.Removable && drive != DriveType.Ram)
                return null;
            string path = Path.GetFullPath(raw).TrimEnd('\\');
            if (path.Length <= 3) return null;

            // Never follow a junction or symlink to a different volume or share.
            const FileAttributes recall = (FileAttributes)(0x40000 | 0x400000);
            const FileAttributes unavailable = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device | recall;
            for (int i = path.IndexOf('\\', 3); i >= 0; i = path.IndexOf('\\', i + 1))
                if ((File.GetAttributes(path.Substring(0, i)) & unavailable) != 0) return null;
            var attrs = File.GetAttributes(path);
            if ((attrs & unavailable) != 0)
                return null;
            return new Item { Path = path, Name = Path.GetFileName(path), IsFolder = (attrs & FileAttributes.Directory) != 0 };
        }
        catch (FileNotFoundException) { missing = true; }
        catch (DirectoryNotFoundException) { missing = true; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        return null;
    }

    public int Add(string[] paths)
    {
        if (paths == null || Items.Count >= Capacity) return 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items) seen.Add(item.Path);
        int added = 0;
        for (int i = 0; i < Math.Min(paths.Length, Capacity * 4) && Items.Count < Capacity; i++)
        {
            bool missing;
            var item = Inspect(paths[i], out missing);
            if (item != null && seen.Add(item.Path)) Items.Insert(added++, item);
        }
        return added;
    }

    public string[] TakePaths(Item only)
    {
        var paths = new List<string>();
        foreach (var item in Items.ToArray())
        {
            if (only != null && only != item) continue;
            bool missing;
            var current = Inspect(item.Path, out missing);
            if (missing) Items.Remove(item);
            else if (current != null && current.IsFolder == item.IsFolder) paths.Add(item.Path);
        }
        return paths.ToArray();
    }
}
