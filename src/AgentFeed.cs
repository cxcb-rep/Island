using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

[DataContract]
sealed class AgentStatus
{
    [DataMember(Name = "name")] public string Name { get; set; }
    [DataMember(Name = "state")] public string State { get; set; }
    [DataMember(Name = "startedAt")] public string StartedAt { get; set; }
    [DataMember(Name = "updatedAt")] public string UpdatedAt { get; set; }
    public DateTime Started, Updated;
}

sealed class AgentFeed
{
    readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AgentStatus));
    readonly Dictionary<string, DateTime> shown = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    readonly DateTime opened = DateTime.UtcNow;

    public void Read(string folder, DateTime now, out AgentStatus running, out AgentStatus completed)
    {
        running = completed = null;
        if (!Directory.Exists(folder)) return;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            files.Add(path);
            AgentStatus item;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length == 0 || stream.Length > 16384) continue;
                    item = serializer.ReadObject(stream) as AgentStatus;
                }
            }
            catch (SerializationException) { continue; }
            catch (System.Xml.XmlException) { continue; }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            if (item == null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 60 ||
                !ParseUtc(item.StartedAt, out item.Started) || !ParseUtc(item.UpdatedAt, out item.Updated) ||
                item.Started > item.Updated || item.Updated > now.AddSeconds(5)) continue;
            if (item.State == "running")
            {
                if (now - item.Updated < TimeSpan.FromMinutes(10) &&
                    (running == null || item.Started > running.Started)) running = item;
                continue;
            }

            if (item.State != "done" && item.State != "error" && item.State != "cancelled") continue;
            DateTime previous;
            if (item.Updated <= opened || now - item.Updated > TimeSpan.FromSeconds(30) ||
                (shown.TryGetValue(path, out previous) && previous >= item.Updated)) continue;
            shown[path] = item.Updated;
            if (completed == null || item.Updated > completed.Updated) completed = item;
        }
        foreach (var path in new List<string>(shown.Keys))
            if (!files.Contains(path)) shown.Remove(path);
    }

    static bool ParseUtc(string value, out DateTime utc)
    {
        DateTimeOffset parsed;
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out parsed))
        {
            utc = parsed.UtcDateTime;
            return true;
        }
        utc = default(DateTime);
        return false;
    }
}
