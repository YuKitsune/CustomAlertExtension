namespace CustomAlertsExtension.Core;

/// <summary>
/// All the active alerts: the alerts of vatSys, and the alerts of other plugins.
/// </summary>
/// <remarks>
/// vatSys and the messenger change the alerts on their own threads, and vatSys reads them on the render thread for each
/// label of each frame. So the store is thread-safe, and the reads do not lock: they use a snapshot that each change
/// replaces.
/// <see cref="Changed"/> occurs after the change, outside the lock, on the thread that made the change. Two changes on
/// different threads can raise their events in a different sequence. Thus, a subscriber that must know the current state
/// of an alert reads it with <see cref="Find"/>, and does not use the event data for it.
/// </remarks>
public sealed class AlertStore
{
    readonly object _lock = new();
    readonly Dictionary<AlertKey, AlertRecord> _alerts = new();
    AlertRecord[] _snapshot = [];
    long _nextSequence;

    public event EventHandler<AlertsChangedEventArgs>? Changed;

    /// <summary>
    /// The active alerts, in the sequence of activation.
    /// </summary>
    public IReadOnlyList<AlertRecord> Alerts => Volatile.Read(ref _snapshot);

    public AlertRecord? Find(AlertKey key)
    {
        lock (_lock)
            return _alerts.TryGetValue(key, out var alert) ? alert : null;
    }

    /// <summary>
    /// Adds the alert. If an alert with the same key is active, changes its content.
    /// </summary>
    /// <remarks>
    /// The state of an alert that is active stays the same: an inhibited alert stays inhibited, as in vatSys. To make a
    /// tone again, deactivate the alert, then activate it.
    /// The state and the sequence of <paramref name="alert"/> are used only for a new alert.
    /// </remarks>
    public void Activate(AlertRecord alert)
    {
        AlertChange change;
        lock (_lock)
        {
            if (_alerts.TryGetValue(alert.Key, out var existing))
            {
                if (alert.HasSameContentAs(existing))
                    return;

                var updated = alert with
                {
                    Inhibited = existing.Inhibited,
                    Cancelled = existing.Cancelled,
                    Sequence = existing.Sequence,
                };
                _alerts[alert.Key] = updated;
                change = new AlertChange(AlertChangeKind.Updated, updated);
            }
            else
            {
                var added = alert with { Sequence = ++_nextSequence };
                _alerts.Add(alert.Key, added);
                change = new AlertChange(AlertChangeKind.Activated, added);
            }

            UpdateSnapshot();
        }

        OnChanged([change]);
    }

    /// <summary>
    /// Inhibits or cancels the alert, or does the opposite.
    /// </summary>
    /// <returns>False if the alert is not active, or already has the state.</returns>
    public bool SetState(AlertKey key, bool inhibited, bool cancelled)
    {
        AlertChange change;
        lock (_lock)
        {
            if (!_alerts.TryGetValue(key, out var existing))
                return false;

            if (existing.Inhibited == inhibited && existing.Cancelled == cancelled)
                return false;

            var changed = existing with { Inhibited = inhibited, Cancelled = cancelled };
            _alerts[key] = changed;
            change = new AlertChange(AlertChangeKind.StateChanged, changed);
            UpdateSnapshot();
        }

        OnChanged([change]);
        return true;
    }

    /// <returns>False if the alert is not active.</returns>
    public bool Deactivate(AlertKey key) => Deactivate([key]) > 0;

    /// <returns>The number of the alerts that were active.</returns>
    public int Deactivate(IEnumerable<AlertKey> keys)
    {
        var changes = new List<AlertChange>();
        lock (_lock)
        {
            foreach (var key in keys)
            {
                if (_alerts.TryGetValue(key, out var existing) && _alerts.Remove(key))
                    changes.Add(new AlertChange(AlertChangeKind.Deactivated, existing));
            }

            if (changes.Count == 0)
                return 0;

            UpdateSnapshot();
        }

        OnChanged(changes);
        return changes.Count;
    }

    /// <summary>
    /// Deactivates all the alerts of the owner.
    /// </summary>
    /// <returns>The number of the alerts that were active.</returns>
    public int DeactivateAll(string owner) =>
        Deactivate(Alerts.Where(a => a.Key.Owner == owner).Select(a => a.Key).ToList());

    /// <summary>
    /// The alerts of the aircraft, in the sequence that vatSys shows them: the alerts that are not inhibited first, then by
    /// priority, then by the sequence of activation.
    /// </summary>
    public IReadOnlyList<AlertRecord> GetAlerts(string? callsign)
    {
        // This runs for each label of each frame. Most aircraft have no alerts, so do not allocate for them.
        List<AlertRecord>? matches = null;
        foreach (var alert in Alerts)
        {
            if (alert.IsFor(callsign))
                (matches ??= []).Add(alert);
        }

        if (matches is null)
            return [];

        // OrderBy is a stable sort, and the snapshot is in the sequence of activation
        return matches
            .OrderBy(a => a.Inhibited ? 1 : 0)
            .ThenBy(a => a.Priority)
            .ToList();
    }

    /// <summary>
    /// The priority of the tone to play: the most urgent alert that is not inhibited or cancelled, and that
    /// <paramref name="isAudible"/> accepts. Null if no alert makes a tone.
    /// </summary>
    /// <param name="isAudible">
    /// True if the alert can make a tone. vatSys makes a tone only for the aircraft that the controller has jurisdiction of.
    /// </param>
    public AlertPriority? GetAuralPriority(Func<AlertRecord, bool> isAudible)
    {
        AlertPriority? priority = null;
        foreach (var alert in Alerts)
        {
            if (alert.Inhibited || alert.Cancelled)
                continue;

            if (priority is not null && alert.Priority >= priority)
                continue;

            if (isAudible(alert))
                priority = alert.Priority;
        }

        return priority;
    }

    void UpdateSnapshot()
    {
        var snapshot = _alerts.Values.OrderBy(a => a.Sequence).ToArray();
        Volatile.Write(ref _snapshot, snapshot);
    }

    void OnChanged(IReadOnlyList<AlertChange> changes) =>
        Changed?.Invoke(this, new AlertsChangedEventArgs(changes));
}
