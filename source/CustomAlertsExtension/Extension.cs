using System.IO;
using CustomAlertsExtension.Core;
using CustomAlertsExtension.Core.Contracts;
using CustomAlertsExtension.Messaging;
using CustomAlertsExtension.VatSys;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using vatsys;
using VatSysExtensions.Core;
using VatSysExtensions.Hosting;
using VatSysExtensions.Messaging;

namespace CustomAlertsExtension;

/// <summary>
/// The vatSys extension. The vatSys Extension Host starts and stops it while vatSys runs.
/// </summary>
/// <remarks>
/// The extension replaces the alert system of vatSys. vatSys and other plugins activate alerts, and the extension shows
/// all of them in the labels and the strips, and plays their tones. See <see cref="AlertsBridge"/>.
/// </remarks>
public class Extension : IExtension
{
#if DEBUG
    public const string Name = "Custom Alerts Extension - Debug";
#else
    public const string Name = "Custom Alerts Extension";
#endif

    /// <summary>
    /// The name that other plugins use to send messages to this extension.
    /// Should be the same as the ID in extension.json.
    /// </summary>
    public const string MailboxName = AlertMessageTypes.Mailbox;

    // The actions that undo things performed during startup, in the opposite sequence of the startup
    readonly Stack<Action> _stopActions = new();

    // The service collection already contains the logging services and ExtensionContext
    public void ConfigureExtension(IServiceCollection services, ExtensionContext context)
    {
        services
            // Write logs to a file in the vatSys Files folder, with a new file each day
            .AddLogging(logging => logging.AddFile(Path.Combine(Helpers.GetFilesFolder(), "CustomAlertsExtension-{Date}.log")))
            .AddErrorWindow(Name)
            .AddPluginMessenger(MailboxName)
            .AddMediatR(c => c
                .RegisterServicesFromAssemblyContaining<Extension>()
                .RegisterServicesFromAssemblyContaining<AlertStore>())
            .AddSingleton<AlertStore>()
            .AddSingleton<AlertStateNotifier>();
    }

    public Task StartAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var logger = serviceProvider.GetRequiredService<ILogger<Extension>>();
        var store = serviceProvider.GetRequiredService<AlertStore>();

        try
        {
            // Patch vatSys first, so that the alerts from other plugins are shown when they arrive
            var bridge = AlertsBridge.Start(store, serviceProvider.GetRequiredService<ILogger<AlertsBridge>>());
            _stopActions.Push(bridge.Dispose);

            var notifier = serviceProvider.GetRequiredService<AlertStateNotifier>();
            notifier.Start();
            _stopActions.Push(notifier.Dispose);

            // Connect the alert messages from other plugins. Add all the handlers before the messenger starts.
            var messenger = serviceProvider.GetRequiredService<IPluginMessenger>();
            var subscriptions = AlertMessaging.Subscribe(messenger, serviceProvider.GetRequiredService<IMediator>());
            _stopActions.Push(subscriptions.Dispose);
            messenger.Start();
        }
        catch
        {
            // Do not leave vatSys patched if the extension did not start
            Stop();
            throw;
        }

        logger.LogInformation("{Name} started", Name);
        return Task.CompletedTask;
    }

    // Undo all that StartAsync did.
    // After the extension is stopped, the extension host will dispose all services registered in IServiceProvider for
    // you, so the messenger closes its mailbox.
    public Task StopAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        Stop();
        return Task.CompletedTask;
    }

    void Stop()
    {
        while (_stopActions.Count > 0)
            _stopActions.Pop()();
    }
}
