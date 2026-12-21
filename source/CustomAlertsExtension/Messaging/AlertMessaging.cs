using System.Text.Json;
using System.Text.Json.Serialization;
using CustomAlertsExtension.Core;
using CustomAlertsExtension.Core.Contracts;
using MediatR;
using Microsoft.Extensions.Logging;
using VatSysExtensions.Messaging;

namespace CustomAlertsExtension.Messaging;

static class AlertMessaging
{
    /// <summary>
    /// The property names are not case-sensitive, and the enums are strings (<c>"P1"</c>, <c>"Emergency"</c>) or numbers.
    /// </summary>
    public static IMessageSerializer Serializer { get; } = new JsonMessageSerializer(new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    });

    /// <summary>
    /// Sends the alert messages from other plugins to the MediatR handlers. Dispose the return value to stop.
    /// </summary>
    /// <remarks>
    /// The messages are not connected with <c>[PluginMessageHandler]</c>, because it does not give the sender to the
    /// handler. The sender is the owner of the alert.
    /// An exception in a handler (for example, a message that is not valid) is logged by the messenger.
    /// </remarks>
    public static IDisposable Subscribe(IPluginMessenger messenger, IMediator mediator)
    {
        var subscriptions = new List<IDisposable>
        {
            messenger.Subscribe(AlertMessageTypes.ActivateAlert, (message, cancellationToken) =>
                mediator.Send(
                    new ActivateAlertCommand(message.Sender, message.Deserialize<ActivateAlertMessage>(Serializer)),
                    cancellationToken)),

            messenger.Subscribe(AlertMessageTypes.DeactivateAlert, (message, cancellationToken) =>
                mediator.Send(
                    new DeactivateAlertCommand(message.Sender, message.Deserialize<DeactivateAlertMessage>(Serializer)),
                    cancellationToken)),

            messenger.Subscribe(AlertMessageTypes.DeactivateAllAlerts, (message, cancellationToken) =>
                mediator.Send(new DeactivateAllAlertsCommand(message.Sender), cancellationToken)),
        };

        return new Subscriptions(subscriptions);
    }

    sealed class Subscriptions(List<IDisposable> subscriptions) : IDisposable
    {
        public void Dispose()
        {
            foreach (var subscription in subscriptions)
                subscription.Dispose();

            subscriptions.Clear();
        }
    }
}

/// <summary>
/// Tells a plugin when the controller inhibits or cancels one of its alerts.
/// </summary>
sealed class AlertStateNotifier(AlertStore store, IPluginMessenger messenger, ILogger<AlertStateNotifier> logger)
    : IDisposable
{
    public void Start() => store.Changed += OnChanged;

    public void Dispose() => store.Changed -= OnChanged;

    void OnChanged(object? sender, AlertsChangedEventArgs e)
    {
        foreach (var change in e.Changes)
        {
            var alert = change.Alert;
            if (change.Kind != AlertChangeKind.StateChanged || alert.Key.Owner == AlertOwners.VatSys)
                continue;

            try
            {
                messenger.Send(
                    alert.Key.Owner,
                    AlertMessageTypes.AlertStateChanged,
                    AlertMessaging.Serializer.ToContent(new AlertStateChangedMessage
                    {
                        Id = alert.Key.Id,
                        Inhibited = alert.Inhibited,
                        Cancelled = alert.Cancelled,
                    }));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cannot tell {Owner} that the alert {Id} changed", alert.Key.Owner, alert.Key.Id);
            }
        }
    }
}
