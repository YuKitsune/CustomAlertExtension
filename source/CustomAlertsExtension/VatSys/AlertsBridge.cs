using System.Collections;
using System.Collections.Concurrent;
using CustomAlertsExtension.Core;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using vatsys;

namespace CustomAlertsExtension.VatSys;

/// <summary>
/// Replaces the alert system of vatSys with the <see cref="AlertStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// The patches (see <see cref="AlertsPatches"/>) send each method of <c>vatsys.Alerts</c> to this class. vatSys adds its
/// alerts to the store, and reads the alerts of an aircraft from the store by callsign. So vatSys shows the alerts of the
/// plugins in the labels and the strips with the same code that shows its own alerts, and this class plays the tones of
/// all of them.
/// </para>
/// <para>
/// vatSys draws <c>vatsys.Alert</c> objects. So each alert in the store has one: the "shadow" of the alert. The shadow of
/// a vatSys alert is the object that vatSys made. The shadow of a plugin alert is made here, and its type selects how
/// vatSys draws it:
/// </para>
/// <list type="bullet">
/// <item>Emergency: <see cref="AlertTypes.EMG"/>. vatSys shows it in the emergency label item with the emergency colour.</item>
/// <item>Warning: <see cref="PluginWarningType"/>. vatSys shows it in the warning label item with the warning colour.</item>
/// </list>
/// <para>
/// The label shows the type of a vatSys alert as its text. The transpiler in <see cref="AlertsPatches"/> shows the name
/// of the shadow when it has one. The shadow of a plugin alert has the text of the alert as its name.
/// </para>
/// <para>
/// An alert in the store has one callsign. A vatSys alert can be on two aircraft (STCA, DUPE). So it has one alert in the
/// store for each aircraft, and the alerts have the same shadow: when the controller inhibits it on one aircraft, it is
/// inhibited on both, as in vatSys.
/// </para>
/// <para>
/// The store has no tracks. vatSys looks for its own alerts by track and type (for example
/// <c>HasAlert(track, AlertTypes.RAM)</c>), so these methods use the tracks in the vatSys shadows. A plugin shadow has no
/// track, so they do not find the plugin alerts, also if the JIT inlines one of them into vatSys and the patch does not
/// run.
/// </para>
/// </remarks>
sealed class AlertsBridge : IDisposable
{
    const string HarmonyId = $"{Extension.MailboxName}.alerts";

    /// <summary>
    /// The type of the shadow of a plugin warning. It is not a vatSys alert type, so no vatSys code looks for it.
    /// </summary>
    const AlertTypes PluginWarningType = (AlertTypes)(1 << 30);

    const AlertTypes PluginEmergencyType = AlertTypes.EMG;

    static volatile AlertsBridge? _current;

    /// <summary>
    /// The bridge that the patches use. Null if the patches are not applied.
    /// </summary>
    public static AlertsBridge? Current => _current;

    readonly AlertStore _store;
    readonly VatSysAlertInterop _interop;
    readonly ILogger _logger;
    readonly Harmony _harmony = new(HarmonyId);
    readonly EventHandler _shadowChangedHandler;

    // vatSys adds and removes its alerts on different threads. The lock makes the check for a duplicate and the add one
    // operation, as the lock in vatsys.Alerts did.
    readonly object _vatSysAlertsLock = new();

    // The vatSys alerts in the sequence that vatSys added them. Changed only in the lock, and replaced, so that the
    // patches can read it without the lock.
    volatile VatSysAlert[] _vatSysAlerts = [];

    // Serializes the changes to the shadows of the plugin alerts
    readonly object _pluginShadowsLock = new();

    // Serializes the changes to the tone
    readonly object _toneLock = new();

    // The shadow of each alert in the store, and the alerts of each shadow. vatsys.Alert does not override Equals, so the
    // shadows are compared by reference.
    readonly ConcurrentDictionary<AlertKey, object> _shadows = new();
    readonly ConcurrentDictionary<object, AlertKey[]> _keys = new();

    // The errors that were logged, so that an error in a method that vatSys calls for each frame is logged once
    readonly ConcurrentDictionary<string, bool> _loggedErrors = new();

    long _nextVatSysAlertId;
    bool _disposed;

    /// <summary>
    /// A vatSys alert, and its alerts in the store: one for each aircraft that has a callsign.
    /// </summary>
    sealed record VatSysAlert(object Shadow, AlertKey[] Keys);

    AlertsBridge(AlertStore store, VatSysAlertInterop interop, ILogger logger)
    {
        _store = store;
        _interop = interop;
        _logger = logger;
        _shadowChangedHandler = OnShadowChanged;
    }

    public VatSysAlertInterop Interop => _interop;

    /// <summary>
    /// Patches vatSys, and moves the alerts that vatSys has to the store. Dispose the bridge to undo it.
    /// </summary>
    /// <exception cref="MissingMemberException">This version of vatSys is not supported.</exception>
    public static AlertsBridge Start(AlertStore store, ILogger logger)
    {
        if (_current is not null)
            throw new InvalidOperationException("The vatSys alerts are already patched.");

        var bridge = new AlertsBridge(store, VatSysAlertInterop.Create(), logger);
        try
        {
            store.Changed += bridge.OnStoreChanged;
            _current = bridge;
            AlertsPatches.Apply(bridge._harmony, bridge._interop);

            // vatSys can have alerts before the extension starts (for example, after a reload of the extension)
            var existing = bridge._interop.TakeVatSysAlerts();
            foreach (var alert in existing)
                bridge.AddVatSysAlert(alert);

            logger.LogInformation("Took over the vatSys alerts. vatSys had {Count} alerts", existing.Count);
            bridge.UpdateTone();
            return bridge;
        }
        catch
        {
            bridge.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Removes the patches, and gives the vatSys alerts back to vatSys. The plugin alerts are no longer shown.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _harmony.UnpatchAll(HarmonyId);
        _current = null;
        _store.Changed -= OnStoreChanged;

        VatSysAlert[] vatSysAlerts;
        lock (_vatSysAlertsLock)
        lock (_pluginShadowsLock)
        {
            vatSysAlerts = _vatSysAlerts;
            _vatSysAlerts = [];

            foreach (var shadow in _keys.Keys)
                _interop.RemovePropertyChangedHandler(shadow, _shadowChangedHandler);

            _shadows.Clear();
            _keys.Clear();
        }

        // Alerts.AddAlert is not patched now, so vatSys keeps the alerts and receives their PropertyChanged events again
        foreach (var alert in vatSysAlerts)
            _interop.AddAlertToVatSys(alert.Shadow);

        // Stop the tone of a plugin alert
        _interop.UpdateVatSysAuralAlerts();
        _interop.RaiseAlertsChanged();
        RequestRedraw();

        _logger.LogInformation("Gave {Count} alerts back to vatSys", vatSysAlerts.Length);
    }

    // Alerts.AddAlert
    public void AddVatSysAlert(object alert)
    {
        lock (_vatSysAlertsLock)
        {
            // As vatSys: an alert of the same type on the same track is a duplicate. vatSys does not compare Track2.
            var type = _interop.GetAlertType(alert);
            var track = _interop.GetTrack(alert);
            if (_vatSysAlerts.Any(a => _interop.GetAlertType(a.Shadow) == type && Equals(_interop.GetTrack(a.Shadow), track)))
                return;

            // A track without a callsign shows no alert. vatSys still has the alert, so that it does not add it again.
            var id = Interlocked.Increment(ref _nextVatSysAlertId);
            var records = new[] { track, _interop.GetTrack2(alert) }
                .Select(t => t is null ? null : GetCallsign(t))
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(callsign => new AlertRecord
                {
                    Key = new AlertKey(AlertOwners.VatSys, $"{type}-{id}-{callsign}"),
                    Callsign = callsign!,
                    Text = type.ToString(),
                    Priority = (AlertPriority)_interop.GetPriority(alert),
                    Style = type is AlertTypes.EMG or AlertTypes.RAD ? AlertStyle.Emergency : AlertStyle.Warning,
                    CanCancel = _interop.CanCancel(alert),
                    Inhibited = _interop.IsInhibited(alert),
                    Cancelled = _interop.IsCancelled(alert),
                })
                .ToArray();

            var keys = records.Select(r => r.Key).ToArray();
            _vatSysAlerts = [.._vatSysAlerts, new VatSysAlert(alert, keys)];
            _keys[alert] = keys;
            foreach (var key in keys)
                _shadows[key] = alert;

            _interop.AddPropertyChangedHandler(alert, _shadowChangedHandler);

            foreach (var record in records)
                _store.Activate(record);
        }
    }

    // Alerts.RemoveAlert, RemoveAlerts, RemoveRadarAlerts, and ClearAllAlerts. Only the vatSys alerts: the plugins
    // deactivate their own alerts.
    public void RemoveVatSysAlerts(Func<object, bool> predicate)
    {
        lock (_vatSysAlertsLock)
        {
            var removed = _vatSysAlerts.Where(a => predicate(a.Shadow)).ToList();
            if (removed.Count == 0)
                return;

            _vatSysAlerts = _vatSysAlerts.Except(removed).ToArray();
            foreach (var alert in removed)
            {
                _interop.RemovePropertyChangedHandler(alert.Shadow, _shadowChangedHandler);
                _keys.TryRemove(alert.Shadow, out _);
                foreach (var key in alert.Keys)
                    _shadows.TryRemove(key, out _);
            }

            _store.Deactivate(removed.SelectMany(a => a.Keys));
        }
    }

    // Alerts.GetAlerts(track) and HasAlert(track): the alerts of the callsign of the track
    public IList GetAlerts(Track? track)
    {
        var list = _interop.NewAlertList();
        if (track is null || GetCallsign(track) is not { } callsign)
            return list;

        foreach (var alert in _store.GetAlerts(callsign))
        {
            // A new plugin alert has its shadow after the Changed event
            if (_shadows.TryGetValue(alert.Key, out var shadow) && !list.Contains(shadow))
                list.Add(shadow);
        }

        return list;
    }

    // Alerts.AircraftAlerts: each shadow once
    public IList GetAllAlerts()
    {
        var list = _interop.NewAlertList();
        foreach (var alert in _vatSysAlerts)
            list.Add(alert.Shadow);

        foreach (var alert in _store.Alerts)
        {
            if (alert.Key.Owner != AlertOwners.VatSys && _shadows.TryGetValue(alert.Key, out var shadow))
                list.Add(shadow);
        }

        return list;
    }

    // Alerts.GetAlerts(track, types), HasAlert(track, types), HasAlert(track, track2, types): only the vatSys alerts, in
    // the same sequence as vatSys
    public IList GetVatSysAlerts(Func<object, bool> predicate)
    {
        var list = _interop.NewAlertList();
        var shadows = _vatSysAlerts
            .Select(a => a.Shadow)
            .Where(predicate)
            .OrderBy(s => _interop.IsInhibited(s) ? 1 : 0)
            .ThenBy(s => _interop.GetPriority(s));

        foreach (var shadow in shadows)
            list.Add(shadow);

        return list;
    }

    // The same comparisons as vatsys.Alerts, with the tracks in the vatSys alert. A null track is the same as a null
    // Track2, as in vatSys.
    public bool IsOnTrack(object shadow, Track? track) =>
        _interop.GetTrack(shadow) == track || _interop.GetTrack2(shadow) == track;

    public bool IsOnTracks(object shadow, Track? track1, Track? track2) =>
        (_interop.GetTrack(shadow) == track1 && _interop.GetTrack2(shadow) == track2)
        || (_interop.GetTrack2(shadow) == track1 && _interop.GetTrack(shadow) == track2);

    // vatSys uses HasFlag with the parameter as the instance: the parameter has all the flags of the type of the alert
    public bool HasType(object shadow, AlertTypes types)
    {
        var type = _interop.GetAlertType(shadow);
        return (types & type) == type;
    }

    /// <summary>
    /// The text in the label. Replaces <c>alert.Type.ToString()</c> in <c>ASDControlDX.PaintLabel</c>.
    /// </summary>
    public string GetLabelText(object shadow)
    {
        var name = _interop.GetName(shadow);
        return string.IsNullOrEmpty(name) ? _interop.GetAlertType(shadow).ToString() : name;
    }

    // Alerts.UpdateAuralAlerts. vatSys calls it when a track changes (for example, when the controller takes
    // jurisdiction), and the store changes call it.
    public void UpdateTone()
    {
        lock (_toneLock)
        {
            var audibleCallsigns = GetAudibleCallsigns();
            var priority = _store.GetAuralPriority(alert => audibleCallsigns.Contains(alert.Callsign));
            _interop.SetTone(priority is { } p ? (AlertPriorities)p : null);
        }
    }

    /// <summary>
    /// Logs the error of a patch. Each place logs its first error only, because vatSys calls some of them for each frame.
    /// </summary>
    public void LogPatchError(string place, Exception exception)
    {
        if (_loggedErrors.TryAdd(place, true))
            _logger.LogError(exception, "Error in the patch of {Place}. vatSys used its own method", place);
    }

    void OnStoreChanged(object? sender, AlertsChangedEventArgs e)
    {
        try
        {
            var pluginChanged = false;
            foreach (var change in e.Changes)
            {
                if (change.Alert.Key.Owner == AlertOwners.VatSys)
                {
                    SyncVatSysShadowState(change.Alert.Key);
                }
                else
                {
                    SyncPluginShadow(change.Alert.Key);
                    pluginChanged = true;
                }
            }

            UpdateTone();
            _interop.RaiseAlertsChanged();

            // vatSys draws its own alert changes on the next radar update. A plugin alert can change at any time.
            if (pluginChanged)
                RequestRedraw();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot show the change of the alerts");
        }
    }

    // Makes the shadow the same as the alert in the store. The events of two threads can be in a different sequence, so
    // the shadow is made from the current alert, and not from the event.
    void SyncPluginShadow(AlertKey key)
    {
        lock (_pluginShadowsLock)
        {
            if (_disposed)
                return;

            var alert = _store.Find(key);
            if (alert is null)
            {
                if (_shadows.TryRemove(key, out var removed))
                {
                    _keys.TryRemove(removed, out _);
                    _interop.RemovePropertyChangedHandler(removed, _shadowChangedHandler);
                }

                return;
            }

            var type = alert.Style == AlertStyle.Emergency ? PluginEmergencyType : PluginWarningType;
            var priority = (AlertPriorities)alert.Priority;

            if (_shadows.TryGetValue(key, out var shadow))
            {
                _interop.Update(shadow, type, priority, alert.CanCancel, alert.Text, alert.Inhibited, alert.Cancelled);
                return;
            }

            shadow = _interop.CreateAlert(type, priority, alert.CanCancel, alert.Text);
            _interop.SetState(shadow, alert.Inhibited, alert.Cancelled);
            _keys[shadow] = [key];
            _shadows[key] = shadow;
            _interop.AddPropertyChangedHandler(shadow, _shadowChangedHandler);
        }
    }

    // The controller changes the state of a vatSys alert on the shadow, so the shadow already has it. This is for a
    // change from somewhere else.
    void SyncVatSysShadowState(AlertKey key)
    {
        if (_store.Find(key) is { } alert && _shadows.TryGetValue(key, out var shadow))
            _interop.SetState(shadow, alert.Inhibited, alert.Cancelled);
    }

    // vatSys calls Inhibit or Cancel on the shadow when the controller clicks the alert in the label. This is on the UI
    // thread: an exception here stops vatSys.
    void OnShadowChanged(object? sender, EventArgs e)
    {
        try
        {
            if (sender is null || !_keys.TryGetValue(sender, out var keys))
                return;

            // All the aircraft of a vatSys alert have the same state
            var inhibited = _interop.IsInhibited(sender);
            var cancelled = _interop.IsCancelled(sender);
            foreach (var key in keys)
                _store.SetState(key, inhibited, cancelled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cannot inhibit or cancel the alert");
        }
    }

    // The callsigns of the active alerts that make a tone: the aircraft that the controller has jurisdiction of. Each
    // FDR and radar track is checked once, because vatSys calls this for each track change.
    HashSet<string> GetAudibleCallsigns()
    {
        var audible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(
            _store.Alerts.Where(a => !a.Inhibited && !a.Cancelled).Select(a => a.Callsign),
            StringComparer.OrdinalIgnoreCase);

        if (wanted.Count == 0)
            return audible;

        foreach (var fdr in FDP2.GetFDRs)
        {
            if (fdr.Callsign is { } callsign && wanted.Contains(callsign) && IsAudibleTrack(MMI.FindTrack(fdr)))
                audible.Add(callsign);
        }

        foreach (var radarTrack in RDP.RadarTracks)
        {
            if (radarTrack.ActualAircraft?.Callsign is { } callsign
                && wanted.Contains(callsign)
                && IsAudibleTrack(MMI.FindTrack(radarTrack)))
                audible.Add(callsign);
        }

        return audible;
    }

    // The same as Alerts.IsMakeSoundState
    static bool IsAudibleTrack(Track? track) =>
        track?.State is MMI.HMIStates.Jurisdiction
            or MMI.HMIStates.GhostJurisdiction
            or MMI.HMIStates.HandoverIn
            or MMI.HMIStates.HandoverOut;

    // The callsign of the FDR, or of the aircraft of a radar track that has no FDR
    static string? GetCallsign(Track track) =>
        track.GetFDR(includeASMGCS: true)?.Callsign ?? track.GetRadarTrack()?.ActualAircraft?.Callsign;

    static void RequestRedraw() => MMI.InvokeOnGUI(() => MMI.RequestRedraw());
}
