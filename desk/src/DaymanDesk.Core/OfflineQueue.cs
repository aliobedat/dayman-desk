using System.Text.Json;

namespace DaymanDesk.Core;

public sealed class QueueItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    /// <summary>"receipt" or "report".</summary>
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset EnqueuedAt { get; set; }
    public int Attempts { get; set; }
    /// <summary>Desk 3: whose it is, a mark of the device token it was made with (DeskAgent.OwnerOf). It goes out with that token or not at all.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Owner { get; set; }
}

/// <summary>
/// Transient: kept, moved to the end, and no other item of its type is tried in this flush (WO-116b: a report's
/// 429/5xx no longer holds the receipts behind it). Offline: kept, and the flush stops (the server is not reached).
/// Kept: another shop's, which cannot be sent now; it stays where it is and the others go on.
/// </summary>
public enum SendOutcome { Sent, Transient, Rejected, Offline, Kept }

/// <summary>
/// A small persistent JSON queue for calls that could not reach the server. Flushed in order; an Offline outcome
/// stops the flush so the network is not hammered.
/// </summary>
public sealed class OfflineQueue
{
    /// <summary>WO-116b: receipts (their QRs are already printed) up to 5000; reports up to 50, and dropped first.</summary>
    public const int MaxItems = 5000;
    public const int MaxReports = 50;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    public static readonly TimeSpan ClockJump = TimeSpan.FromDays(60);
    /// <summary>A flush saves after this many changes (and at its end), not after each: 5000 items are ~2 MB.</summary>
    const int SaveEvery = 25;

    readonly string _path;
    readonly object _lock = new();
    readonly Func<DateTimeOffset> _now;
    readonly RollingLog? _log;
    List<QueueItem> _items;

    public OfflineQueue(string path, Func<DateTimeOffset>? now = null, RollingLog? log = null)
    {
        _path = path;
        _now = now ?? (() => Amman.Now);
        _log = log;
        _items = Load(path);
    }

    public int Count { get { lock (_lock) return _items.Count; } }

    /// <summary>
    /// WO-118: called (outside the queue's lock) for each item dropped unsent by MaxAge or MaxItems; the agent reports a
    /// dropped receipt's printed pool code for voiding. A property, so a rebuilt agent replaces the old one's handler.
    /// </summary>
    public Action<QueueItem>? Dropped { get; set; }

    void NotifyDropped(List<QueueItem>? dropped)
    {
        if (dropped == null) return;
        foreach (var d in dropped)
        {
            try { Dropped?.Invoke(d); }
            catch (Exception ex) { _log?.Warn("queue drop handler: " + ex.GetType().Name); }
        }
    }

    public IReadOnlyList<QueueItem> Snapshot() { lock (_lock) return _items.ToList(); }

    /// <summary>What waits under one mark (null: written by an older version) gets another.</summary>
    /// <returns>How many receipts.</returns>
    public int Retag(string? from, string to)
    {
        lock (_lock)
        {
            var mine = _items.Where(i => i.Owner == from).ToList();
            if (mine.Count == 0) return 0;
            foreach (var i in mine) i.Owner = to;
            Save();
            return mine.Count(i => i.Type == "receipt");
        }
    }

    public void Enqueue<T>(string type, T payload, string? owner = null)
    {
        List<QueueItem>? dropped = null;
        lock (_lock)
        {
            _items.Add(new QueueItem
            {
                Type = type,
                Payload = JsonSerializer.Serialize(payload, DeskApiClient.Json),
                EnqueuedAt = _now(), Owner = owner,
            });
            if (_items.Count(i => i.Type != "receipt") > MaxReports) DropOldest(report: true, ref dropped);
            while (_items.Count > MaxItems) DropOldest(report: _items.Any(i => i.Type != "receipt"), ref dropped);
            Save();
        }
        NotifyDropped(dropped);
    }

    void DropOldest(bool report, ref List<QueueItem>? dropped)
    {
        int i = _items.FindIndex(x => (x.Type != "receipt") == report);
        if (i < 0) i = 0;
        (dropped ??= new()).Add(_items[i]);
        _items.RemoveAt(i);
    }

    /// <summary>Each item is tried at most once per flush, oldest first.</summary>
    /// <returns>Number of items sent.</returns>
    public async Task<int> FlushAsync(Func<QueueItem, Task<SendOutcome>> send)
    {
        int sent = 0, unsaved = 0;
        List<QueueItem> pass;
        List<QueueItem>? dropped = null;
        lock (_lock)
        {
            var cutoff = _now() - MaxAge;
            // Months old: this PC's clock was wrong when it was sold (an empty battery says 2009). It gets its days from now.
            foreach (var i in _items.Where(i => i.EnqueuedAt < _now() - ClockJump).ToList()) i.EnqueuedAt = _now();
            dropped = _items.Where(i => i.EnqueuedAt < cutoff).ToList();
            if (_items.RemoveAll(i => i.EnqueuedAt < cutoff) > 0) Save();
            pass = _items.ToList();
        }
        NotifyDropped(dropped);
        var failedTypes = new HashSet<string>();
        try
        {
            foreach (var item in pass)
            {
                if (failedTypes.Contains(item.Type)) continue;
                lock (_lock) if (!_items.Contains(item)) continue; // dropped by the cap meanwhile
                var outcome = await send(item).ConfigureAwait(false);
                if (outcome == SendOutcome.Kept) continue;
                lock (_lock)
                {
                    unsaved++;
                    if (outcome is SendOutcome.Transient or SendOutcome.Offline)
                    {
                        item.Attempts++;
                        if (outcome == SendOutcome.Offline) return sent;
                        // WO-116b: this one goes last; the other type still goes.
                        failedTypes.Add(item.Type);
                        if (_items.Remove(item)) _items.Add(item);
                    }
                    else _items.Remove(item);
                    if (unsaved >= SaveEvery) { Save(); unsaved = 0; }
                }
                if (outcome == SendOutcome.Sent) sent++;
            }
            return sent;
        }
        finally { if (unsaved > 0) lock (_lock) Save(); }
    }

    List<QueueItem> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return JsonSerializer.Deserialize<List<QueueItem>>(File.ReadAllText(path), DeskApiClient.Json) ?? new();
        }
        catch (Exception ex)
        {
            // A corrupt queue must never stop the program; WO-116b: it is kept aside, not silently overwritten.
            try
            {
                var bad = path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                File.Move(path, bad);
                _log?.Error($"queue.json unreadable ({ex.GetType().Name}): moved to {Path.GetFileName(bad)}, starting empty");
            }
            catch (Exception e2) { _log?.Error($"queue.json unreadable ({ex.GetType().Name}) and not moved aside: {e2.Message}"); }
            return new();
        }
    }

    void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        FileUtil.WriteAllTextDurable(tmp, JsonSerializer.Serialize(_items, DeskApiClient.Json));
        FileUtil.MoveOverwrite(tmp, _path);
    }
}
