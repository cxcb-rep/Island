using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

[DataContract]
sealed class CustomWidget
{
    [DataMember(Name = "name")] public string Name { get; set; }
    [DataMember(Name = "value")] public string Value { get; set; }
    [DataMember(Name = "color")] public string Color { get; set; }
    public string Id;
    public DateTime Modified;

    public static List<CustomWidget> ReadAll(string folder)
    {
        var items = new List<CustomWidget>();
        if (!Directory.Exists(folder)) return items;
        var serializer = new DataContractJsonSerializer(typeof(CustomWidget));
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            if (!Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}$")) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length == 0 || stream.Length > 16384) continue;
                    var item = serializer.ReadObject(stream) as CustomWidget;
                    if (item == null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 60 ||
                        item.Name.IndexOfAny(new[] {'\n', '\r'}) >= 0 ||
                        string.IsNullOrWhiteSpace(item.Value) || item.Value.Length > 48 ||
                        item.Value.IndexOfAny(new[] {'\n', '\r'}) >= 0) continue;
                    item.Id = id;
                    item.Modified = File.GetLastWriteTimeUtc(path);
                    if (item.Color == null || !Regex.IsMatch(item.Color, @"^#[0-9A-Fa-f]{6}$")) item.Color = "#61D8C6";
                    items.Add(item);
                }
            }
            catch (SerializationException) { }
            catch (System.Xml.XmlException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        items.Sort((a,b) => {
            int byTime = b.Modified.CompareTo(a.Modified);
            return byTime != 0 ? byTime : StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id);
        });
        return items;
    }
}
