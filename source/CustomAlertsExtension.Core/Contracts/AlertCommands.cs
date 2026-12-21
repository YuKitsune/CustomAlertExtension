using MediatR;

namespace CustomAlertsExtension.Core.Contracts;

// The messages from other plugins, with the plugin that sent them. The sender is the owner of the alert, so that a
// plugin cannot change the alerts of a different plugin.

/// <param name="Sender">The mailbox name of the plugin that sent the message.</param>
public sealed record ActivateAlertCommand(string Sender, ActivateAlertMessage Message) : IRequest;

/// <param name="Sender">The mailbox name of the plugin that sent the message.</param>
public sealed record DeactivateAlertCommand(string Sender, DeactivateAlertMessage Message) : IRequest;

/// <param name="Sender">The mailbox name of the plugin that sent the message.</param>
public sealed record DeactivateAllAlertsCommand(string Sender) : IRequest;

/// <summary>
/// A message from a plugin is not valid. The extension logs the error, and ignores the message.
/// </summary>
public sealed class InvalidAlertMessageException(string message) : Exception(message);
