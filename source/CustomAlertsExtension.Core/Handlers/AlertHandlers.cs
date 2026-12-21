using MediatR;
using CustomAlertsExtension.Core.Contracts;

namespace CustomAlertsExtension.Core.Handlers;

public sealed class ActivateAlertHandler(AlertStore store) : IRequestHandler<ActivateAlertCommand>
{
    public Task Handle(ActivateAlertCommand request, CancellationToken cancellationToken)
    {
        var owner = AlertHandlerValidation.ValidateSender(request.Sender);
        var message = request.Message;

        var id = AlertHandlerValidation.ValidateId(message.Id);

        if (string.IsNullOrWhiteSpace(message.Callsign))
            throw new InvalidAlertMessageException($"Alert {id} from {owner} has no callsign.");

        if (string.IsNullOrWhiteSpace(message.Text))
            throw new InvalidAlertMessageException($"Alert {id} from {owner} has no text.");

        if (!Enum.IsDefined(typeof(AlertPriority), message.Priority))
            throw new InvalidAlertMessageException(
                $"Alert {id} from {owner} has the priority {(int)message.Priority}. Use P1, P2, P3, or P4.");

        if (!Enum.IsDefined(typeof(AlertStyle), message.Style))
            throw new InvalidAlertMessageException(
                $"Alert {id} from {owner} has the style {(int)message.Style}. Use Warning or Emergency.");

        store.Activate(new AlertRecord
        {
            Key = new AlertKey(owner, id),
            Text = message.Text.Trim(),
            Priority = message.Priority,
            Style = message.Style,
            CanCancel = message.CanCancel,
            Callsign = message.Callsign.Trim(),
        });

        return Task.CompletedTask;
    }
}

public sealed class DeactivateAlertHandler(AlertStore store) : IRequestHandler<DeactivateAlertCommand>
{
    public Task Handle(DeactivateAlertCommand request, CancellationToken cancellationToken)
    {
        var owner = AlertHandlerValidation.ValidateSender(request.Sender);
        var id = AlertHandlerValidation.ValidateId(request.Message.Id);

        // An alert that is not active is not an error: the plugin cannot know if the extension restarted
        store.Deactivate(new AlertKey(owner, id));
        return Task.CompletedTask;
    }
}

public sealed class DeactivateAllAlertsHandler(AlertStore store) : IRequestHandler<DeactivateAllAlertsCommand>
{
    public Task Handle(DeactivateAllAlertsCommand request, CancellationToken cancellationToken)
    {
        store.DeactivateAll(AlertHandlerValidation.ValidateSender(request.Sender));
        return Task.CompletedTask;
    }
}

static class AlertHandlerValidation
{
    public static string ValidateSender(string sender)
    {
        if (string.IsNullOrWhiteSpace(sender))
            throw new InvalidAlertMessageException("The message has no sender.");

        // Only vatSys can change the alerts of vatSys
        if (string.Equals(sender, AlertOwners.VatSys, StringComparison.OrdinalIgnoreCase))
            throw new InvalidAlertMessageException($"A plugin cannot use the mailbox name {AlertOwners.VatSys}.");

        return sender;
    }

    public static string ValidateId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidAlertMessageException("The alert has no ID.");

        return id!.Trim();
    }
}
