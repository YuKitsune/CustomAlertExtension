namespace CustomAlertsExtension.Core;

/// <summary>
/// The priority of an alert. P1 is the most urgent. The priority selects the aural tone, and the label colours that the
/// profile sets for each priority. The values are the same as <c>vatsys.AlertPriorities</c>.
/// </summary>
public enum AlertPriority
{
    P1 = 1,
    P2 = 2,
    P3 = 3,
    P4 = 4,
}

/// <summary>
/// How vatSys shows the alert.
/// </summary>
public enum AlertStyle
{
    /// <summary>
    /// Shown in the warning label item (like STCA or CLAM), with the warning colour on the label and the strip border.
    /// </summary>
    Warning,

    /// <summary>
    /// Shown in the emergency label item (like EMG or RAD), with the emergency colour on the label and the strip border.
    /// </summary>
    Emergency,
}

/// <summary>
/// Identifies an alert. Each owner has its own IDs, so two plugins can use the same ID.
/// </summary>
/// <param name="Owner">
/// The mailbox name of the plugin that activated the alert, or <see cref="AlertOwners.VatSys"/> for the alerts of vatSys.
/// </param>
/// <param name="Id">The ID that the owner gave the alert.</param>
public sealed record AlertKey(string Owner, string Id)
{
    public override string ToString() => $"{Owner}/{Id}";
}

public static class AlertOwners
{
    /// <summary>
    /// The owner of the alerts that vatSys makes (STCA, CLAM, RAM, EMG, and the others).
    /// </summary>
    public const string VatSys = "vatsys";
}

/// <summary>
/// An active alert.
/// </summary>
public sealed record AlertRecord
{
    public required AlertKey Key { get; init; }

    /// <summary>
    /// The text in the label item. vatSys uses four characters for a warning and three for an emergency.
    /// </summary>
    public required string Text { get; init; }

    public required AlertPriority Priority { get; init; }

    public AlertStyle Style { get; init; } = AlertStyle.Warning;

    /// <summary>
    /// If true, the controller can cancel the alert after they inhibit it. A cancelled alert is not shown.
    /// </summary>
    public bool CanCancel { get; init; }

    /// <summary>
    /// The aircraft that shows the alert.
    /// </summary>
    public required string Callsign { get; init; }

    /// <summary>
    /// The controller acknowledged the alert. It does not make a tone, and has no border.
    /// </summary>
    public bool Inhibited { get; init; }

    /// <summary>
    /// The controller removed the alert from the display. It stays active until the owner deactivates it.
    /// </summary>
    public bool Cancelled { get; init; }

    /// <summary>
    /// The sequence of activation. The alerts with the same priority are in this sequence, as in vatSys.
    /// </summary>
    public long Sequence { get; init; }

    /// <summary>
    /// True if the aircraft with the callsign shows the alert.
    /// </summary>
    public bool IsFor(string? callsign) =>
        !string.IsNullOrEmpty(callsign) && string.Equals(Callsign, callsign, StringComparison.OrdinalIgnoreCase);

    // True if the alert shows the same thing. The state (inhibited and cancelled) and the sequence are not compared.
    internal bool HasSameContentAs(AlertRecord other) =>
        Key == other.Key
        && Text == other.Text
        && Priority == other.Priority
        && Style == other.Style
        && CanCancel == other.CanCancel
        && string.Equals(Callsign, other.Callsign, StringComparison.OrdinalIgnoreCase);
}

public enum AlertChangeKind
{
    Activated,

    /// <summary>
    /// The owner activated the alert again with different content.
    /// </summary>
    Updated,

    /// <summary>
    /// The alert was inhibited or cancelled.
    /// </summary>
    StateChanged,

    Deactivated,
}

/// <param name="Kind">What changed.</param>
/// <param name="Alert">The alert after the change. For <see cref="AlertChangeKind.Deactivated"/>, the alert before it was removed.</param>
public sealed record AlertChange(AlertChangeKind Kind, AlertRecord Alert);

public sealed class AlertsChangedEventArgs(IReadOnlyList<AlertChange> changes) : EventArgs
{
    public IReadOnlyList<AlertChange> Changes { get; } = changes;
}
