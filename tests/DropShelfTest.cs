using System;
using System.IO;
using System.Linq;

class DropShelfTest
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "IslandTest-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "Новая папка");
        string a = Path.Combine(root, "Фото 1.png"), b = Path.Combine(root, "notes.txt");
        string[] extra = Enumerable.Range(0, DropShelf.Capacity + 2)
            .Select(i => Path.Combine(root, i + ".txt")).ToArray();
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(a, "first");
            File.WriteAllText(b, "second");
            var shelf = new DropShelf();
            var items = shelf.Items;
            string[] rejected = { null, "", ".", "notes.txt", Path.GetPathRoot(root), b + ":stream",
                @"\\server\share\file", @"\\?\C:\file", @"C:relative", a + "\0", b + ".missing" };
            Check(shelf.Add(null) == 0 && shelf.Add(rejected) == 0, "Rejected paths");
            Check(shelf.Add(new[] { a, a.ToUpperInvariant(), Path.Combine(root, ".", Path.GetFileName(a)) }) == 1,
                "Duplicate paths");
            var first = items[0];
            Check(first.Name == "Фото 1.png" && !first.IsFolder && first.Fade == 0, "Initial file data");
            Check(shelf.Add(new[] { b, a, folder + "\\", b }) == 2, "Mixed batch");
            Check(items[2] == first && items[1].IsFolder && items[1].Name == "Новая папка", "Item identity");
            Check(shelf.TakePaths(null).SequenceEqual(new[] { b, folder, a }), "Stable batch order");
            Check(shelf.TakePaths(first).SequenceEqual(new[] { a }) && items.Count == 3, "Single drag");
            File.Delete(b);
            Check(shelf.TakePaths(first).Length == 1 && items.Count == 3, "Unrelated item retained");
            Check(shelf.TakePaths(items[0]).Length == 0 && items.Count == 2, "Missing file");
            Directory.Delete(folder);
            Check(shelf.TakePaths(null).SequenceEqual(new[] { a }) && items.Count == 1, "Missing folder");

            foreach (string path in extra) File.WriteAllText(path, "original");
            Check(shelf.Add(extra) == DropShelf.Capacity - 1 && shelf.Add(extra) == 0, "Capacity");
            Check(shelf.TakePaths(null).SequenceEqual(extra.Take(DropShelf.Capacity - 1).Concat(new[] { a })),
                "Truncated batch order");
            items.Clear();
            Check(shelf.TakePaths(first).Length == 0, "Removed item");
            Check(File.ReadAllText(a) == "first" && extra.All(path => File.ReadAllText(path) == "original"),
                "Original files remain unchanged");
            Console.WriteLine("DropShelf OK");
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
            foreach (string path in extra) File.Delete(path);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Delete(root);
        }
    }
}
