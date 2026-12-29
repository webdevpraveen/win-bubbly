using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Bubbly
{
    public sealed class ChatHistoryItem
    {
        public string Id { get; set; }
        public string SenderRole { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
        public string Reaction { get; set; }
        public int BurstCount { get; set; }
        public long TimestampUtcMs { get; set; }

        public ChatHistoryItem()
        {
            Id = "";
            SenderRole = "";
            Kind = "text";
            Text = "";
            Reaction = "";
            BurstCount = 1;
        }
    }

    public sealed class MessageHistoryStore
    {
        public const long RetentionMs = 3600000L; // 1 hour
        private const int MaxEntries = 200;

        private readonly string _path;
        private readonly List<ChatHistoryItem> _items = new List<ChatHistoryItem>();
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public MessageHistoryStore(string path)
        {
            _path = path;
            Load();
        }

        public void Load()
        {
            _items.Clear();
            try
            {
                if (!string.IsNullOrEmpty(_path) && File.Exists(_path))
                {
                    string raw = File.ReadAllText(_path, Encoding.UTF8);
                    var loaded = _json.Deserialize<List<ChatHistoryItem>>(raw);
                    if (loaded != null)
                        _items.AddRange(loaded);
                }
            }
            catch
            {
                _items.Clear();
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            PruneExpired(now);
        }

        public bool PruneExpired(long nowUtcMs)
        {
            long cutoff = nowUtcMs - RetentionMs;
            int before = _items.Count;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i] == null || _items[i].TimestampUtcMs < cutoff)
                    _items.RemoveAt(i);
            }
            return _items.Count != before;
        }

        public bool AddOrDeduplicate(ChatHistoryItem item, long nowUtcMs)
        {
            if (item == null) return false;
            PruneExpired(nowUtcMs);

            if (!string.IsNullOrEmpty(item.Id))
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, item.Id, StringComparison.Ordinal))
                        return false;
                }
            }

            if (item.TimestampUtcMs <= 0)
                item.TimestampUtcMs = nowUtcMs;

            _items.Add(item);
            if (_items.Count > MaxEntries)
                _items.RemoveRange(0, _items.Count - MaxEntries);

            Save();
            return true;
        }

        public List<ChatHistoryItem> GetRecentItems(long nowUtcMs)
        {
            if (PruneExpired(nowUtcMs))
                Save();

            return new List<ChatHistoryItem>(_items);
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(_path)) return;
            try
            {
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = _json.Serialize(_items);
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                try
                {
                    if (File.Exists(_path))
                        File.Replace(tmp, _path, null);
                    else
                        File.Move(tmp, _path);
                }
                catch
                {
                    File.Copy(tmp, _path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
            catch
            {
            }
        }
    }
}
