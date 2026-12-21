namespace CustomAlertsExtension.Core.Contracts;

// The messages between this extension and other plugins. Other plugins do not reference this assembly. They send JSON
// with the same property names (see the README). The names are not case-sensitive, and the enums are strings or numbers.

public static class AlertMessageTypes
{
    /// <summary>
    /// The mailbox of the extension. Other plugins send the alert messages to it.
    /// </summary>
    public const string Mailbox = "dev.eoinmotherway.custom-alerts";

    /// <summary>
    /// Plugin to extension: activates an alert, or changes an active alert. Payload: <see cref="ActivateAlertMessage"/>.
    /// </summary>
    public const string ActivateAlert = Mailbox + ".activate-alert";

    /// <summary>
    /// Plugin to extension: deactivates an alert. Payload: <see cref="DeactivateAlertMessage"/>.
    /// </summary>
    public const string DeactivateAlert = Mailbox + ".deactivate-alert";

    /// <summary>
    /// Plugin to extension: deactivates all the alerts of the plugin. No payload.
    /// </summary>
    public const string DeactivateAllAlerts = Mailbox + ".deactivate-all-alerts";

    /// <summary>
    /// Extension to plugin: the controller inhibited or cancelled an alert of the plugin. Payload:
    /// <see cref="AlertStateChangedMessage"/>.
    /// </summary>
    public const string AlertStateChanged = Mailbox + ".alert-state-changed";
}

public sealed record ActivateAlertMessage
{
    /// <summary>
    /// Identifies the alert among the alerts of the plugin. Send the same ID to change or deactivate the alert.
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// The aircraft that shows the alert. For an alert on two aircraft (for example, a conflict), activate one alert for
    /// each aircraft.
    /// </summary>
    public string Callsign { get; init; } = "";

    /// <summary>
    /// The text in the label. The warning label item is four characters wide, and the emergency label item three.
    /// </summary>
    public string Text { get; init; } = "";

    public AlertPriority Priority { get; init; }

    public AlertStyle Style { get; init; } = AlertStyle.Warning;

    /// <summary>
    /// If true, the controller can cancel the alert after they inhibit it.
    /// </summary>
    public bool CanCancel { get; init; }
}

public sealed record DeactivateAlertMessage
{
    public string Id { get; init; } = "";
}

public sealed record AlertStateChangedMessage
{
    public string Id { get; init; } = "";

    public bool Inhibited { get; init; }

    public bool Cancelled { get; init; }
}
