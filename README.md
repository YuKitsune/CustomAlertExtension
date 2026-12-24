<h1 align="center">
  Custom Alerts Extension
</h1>

<h3 align="center">
  Replaces the vatSys alert system, so that other plugins can raise alerts in the labels and the strips.

  [![GitHub Workflow Status](https://img.shields.io/github/actions/workflow/status/YuKitsune/CustomAlertExtension/build.yml?branch=main)](https://github.com/YuKitsune/CustomAlertExtension/actions/workflows/build.yml)
  [![License](https://img.shields.io/github/license/YuKitsune/CustomAlertExtension)](https://github.com/YuKitsune/CustomAlertExtension/blob/main/LICENSE)
  [![Latest Release](https://img.shields.io/github/v/release/YuKitsune/CustomAlertExtension?include_prereleases)](https://github.com/YuKitsune/CustomAlertExtension/releases)
  [![built with Fallout](https://img.shields.io/badge/built%20with-Fallout-F5C800?logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCI%2BPGNpcmNsZSBjeD0iMTIiIGN5PSIxMiIgcj0iMTIiIGZpbGw9IiNGNUM4MDAiLz48ZyBmaWxsPSIjMTExIj48Y2lyY2xlIGN4PSIxMiIgY3k9IjEyIiByPSIzLjEiLz48cGF0aCBkPSJNOS45OSA5LjAyQTMuNiAzLjYgMCAwIDEgMTQuMDEgOS4wMkwxOC40OSAyLjM4QTExLjYgMTEuNiAwIDAgMCA1LjUxIDIuMzhaTTE1LjU5IDExLjc1QTMuNiAzLjYgMCAwIDEgMTMuNTggMTUuMjRMMTcuMDkgMjIuNDNBMTEuNiAxMS42IDAgMCAwIDIzLjU3IDExLjE5Wk0xMC40MiAxNS4yNEEzLjYgMy42IDAgMCAxIDguNDEgMTEuNzVMMC40MyAxMS4xOUExMS42IDExLjYgMCAwIDAgNi45MSAyMi40M1oiLz48L2c%2BPC9zdmc%2B)](https://github.com/Fallout-build/Fallout)
</h3>

> [!WARNING]
> **This repository is archived, and the Custom Alerts Extension is no longer maintained.**
>
> The [`VatSysExtensions.Alerts`](https://github.com/YuKitsune/VatSysExtensions/tree/main/source/VatSysExtensions.Alerts)
> library in [VatSysExtensions](https://github.com/YuKitsune/VatSysExtensions) replaces it. In place of an extension that
> other plugins send messages to, each plugin merges the library and activates its alerts with `IAlertService`. 
>
> Do not install the Custom Alerts Extension.

vatSys shows its alerts (STCA, CLAM, RAM, EMG, and the others) in the warning and emergency label items, draws a border
around the label and the strip, and plays a tone for the most urgent alert. Plugins cannot add to these alerts.

This extension takes over the vatSys alert system. vatSys and other plugins activate alerts, and the extension shows all
of them in the same way: the text in the existing label items, the label colours of the priority, the label and strip
borders, and the tones. No new label item is necessary.

## Raising alerts from a plugin

Send JSON messages with [VatSysExtensions.Messaging](https://github.com/YuKitsune/vatSysToolbox) to the mailbox
`dev.eoinmotherway.custom-alerts`. The alerts belong to the plugin that sends them: a plugin cannot change the alerts of a
different plugin. The property names are not case-sensitive. The enums are strings or numbers.

### Depend on the extension

If your plugin is an extension for the [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost),
add the Custom Alerts Extension to the `dependencies` of your `extension.json`. The key is the ID of the extension, and
the value is a [NuGet version range](https://learn.microsoft.com/nuget/concepts/package-versioning#version-ranges):

```json
{
  "schemaVersion": "1.0.0",
  "id": "dev.example.hold",
  "name": "Hold Extension",
  "version": "1.0.0",
  "entryAssembly": "HoldExtension.dll",
  "dependencies": {
    "dev.eoinmotherway.custom-alerts": "[1.0.0, 2.0.0)"
  }
}
```

The extension host then:

- Starts the Custom Alerts Extension before your extension, and stops it after your extension.
- Does not start your extension if the Custom Alerts Extension is not installed, or has no version in the range.
- Enables the Custom Alerts Extension when the controller enables your extension.

A plugin that vatSys loads without the extension host cannot declare a dependency. Its messages wait in the mailbox
until the Custom Alerts Extension starts, so it can send them when it starts.

### Activate an alert

Type: `dev.eoinmotherway.custom-alerts.activate-alert`

```json
{
  "Id": "hold-QFA1",
  "Callsign": "QFA1",
  "Text": "HOLD",
  "Priority": "P2",
  "Style": "Warning",
  "CanCancel": true
}
```

| Property    | Required | Description                                                                                                                                                                           |
|-------------|----------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `Id`        | Yes      | Identifies the alert among the alerts of your plugin. Use the same ID to change or deactivate the alert.                                                                              |
| `Callsign`  | Yes      | The aircraft that shows the alert. For an alert on two aircraft (for example, a conflict), activate one alert for each aircraft.                                                       |
| `Text`      | Yes      | The text in the label. The warning label item is four characters wide, and the emergency label item is three. Longer text is not cut.                                                |
| `Priority`  | Yes      | `P1` (most urgent) to `P4`. Selects the tone, and the label colours that the profile sets for the priority.                                                                          |
| `Style`     | No       | `Warning` (default): the warning label item and the warning colour. `Emergency`: the emergency label item and the emergency colour.                                                  |
| `CanCancel` | No       | If `true`, the controller can cancel the alert after they inhibit it. A cancelled alert is not shown. Default `false`.                                                                 |

If the alert is already active, the message changes it. The state of the alert does not change: an inhibited alert stays
inhibited, as in vatSys. To make a tone again, deactivate the alert, then activate it.

### Deactivate an alert

Type: `dev.eoinmotherway.custom-alerts.deactivate-alert`

```json
{ "Id": "hold-QFA1" }
```

### Deactivate all the alerts of your plugin

Type: `dev.eoinmotherway.custom-alerts.deactivate-all-alerts`, with no payload. Send it when your plugin starts or stops.

### When the controller inhibits or cancels an alert

The extension sends the message `dev.eoinmotherway.custom-alerts.alert-state-changed` to your plugin:

```json
{ "Id": "hold-QFA1", "Inhibited": true, "Cancelled": false }
```

### How vatSys shows the alerts

As in vatSys:

- The label shows the first alert that is not cancelled. The alerts that are not inhibited are first, then the most
  urgent.
- The border is drawn only for the tracks that the controller has jurisdiction of, and only if the alert is not
  inhibited.
- The tone is the tone of the most urgent alert that is not inhibited or cancelled, on a track that the controller has
  jurisdiction of (also handovers in and out).
- The controller clicks the alert in the label to inhibit it, and clicks it again to cancel it (if `CanCancel`).

The alerts of a plugin stay active until the plugin deactivates them, also when the track is removed or the controller
disconnects. They are removed when the extension stops.

## How it works

```mermaid
flowchart LR
    BuiltIn["vatSys built-in alerts<br/>(STCA, CLAM, RAM, EMG, ...)"]
    Others["Other extensions<br/>and plugins"]
    InShim[/"Shim"/]
    Extension["Custom Alerts Extension"]
    OutShim[/"Shim"/]
    Display["vatSys labels, strips<br/>and tones"]

    BuiltIn --> InShim --> Extension
    Others -- messages --> Extension
    Extension --> OutShim --> Display
    BuiltIn -. "link removed" .-x Display
```

In plain English:

1. **vatSys keeps raising its own alerts, as before.** When vatSys detects a conflict, a level bust or an emergency, it
   adds the alert to its alert system. A shim catches that call, and sends the alert to the extension instead.
   vatSys does not notice the difference.
2. **Other plugins raise alerts by sending messages.** A plugin sends an "activate alert" message with a callsign, some
   text and a priority. The extension checks the message, and adds the alert to the same list. The plugin sends a
   "deactivate alert" message when the alert is no longer needed.
3. **There is one list of alerts.** The alerts from vatSys and from the plugins sit side by side, and the extension
   sorts them by priority in the same way as vatSys.
4. **vatSys still draws everything.** When vatSys paints a track label or a strip, it asks its alert system for the
   alerts of the aircraft. A shim answers from the list of the extension. For a plugin alert, the shim gives vatSys a
   stand-in alert with the plugin's text, so vatSys draws it in the normal warning or emergency label item, with the
   normal colours and border. No new label item is necessary.
5. **The tone follows the most urgent alert.** When the list changes, the extension finds the most urgent alert that the
   controller has not inhibited or cancelled, on an aircraft that the controller has jurisdiction of, and plays the tone
   of its priority.
6. **The controller handles the alerts as usual.** A click on the alert in the label inhibits it, and a second click
   cancels it. The extension records this, and tells the plugin that owns the alert.
7. **When the extension stops, vatSys gets its alert system back.** The extension removes its patches, and gives the
   vatSys alerts back to vatSys. The plugin alerts disappear.

If a vatSys update changes the parts of vatSys that the extension uses, the extension does not start, and shows an
error. vatSys then uses its own alert system.

## Installing

Install one of these, not both. If both are installed, vatSys runs the extension two times.

- **The extension** (`.vsext`): needs the [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost).
  The extension host can start, stop, and reload it while vatSys runs, and starts it before the extensions that depend
  on it.
- **The plugin** (`.zip`): for vatSys without the extension host. Extract it into the vatSys `Plugins` directory, then run
  `unblock-dlls.bat`.

Both contain `0Harmony.dll`, which stays a separate assembly, because Harmony shares its patches between all the plugins
that use it.

## Building

You need the [.NET SDK 10.0.401 or later](https://dotnet.microsoft.com/download). The tests run on Windows, macOS, and
Linux. To build the extension, you need Windows and [.NET Framework 4.7.2](https://dotnet.microsoft.com/download/dotnet-framework)
or later. If vatSys is not installed, the build downloads it.

The build uses [Fallout](https://github.com/Fallout-build/Fallout). Install it in the root of the repository:

```shell
dotnet tool restore
```

| Command                                                         | What it does                                                                     |
|-----------------------------------------------------------------|----------------------------------------------------------------------------------|
| `dotnet fallout compile`                                        | Builds the extension and the plugin.                                             |
| `dotnet fallout test`                                           | Runs the tests.                                                                  |
| `dotnet fallout install-extension --profile-name "<profile>"`   | Builds the extension, and installs it in the profile.                            |
| `dotnet fallout install-plugin --profile-name "<profile>"`      | Builds the plugin, and installs it in the profile.                               |
| `dotnet fallout uninstall --profile-name "<profile>"`           | Removes the extension and the plugin from the profile.                           |

Without `--profile-name`, the install targets install into `<vatSys directory>\bin\Plugins`, which can need
administrator privileges. While vatSys runs, run `install-extension` again, then select **Reload** in the Extension
Manager to load the new build.

## Project Structure

- `CustomAlertsExtension`: The vatSys extension. It connects vatSys to the logic in `CustomAlertsExtension.Core`. This is
  the only project that references vatSys.
- `CustomAlertsExtension.Core`: The alert store, the message contracts, and the handlers. It targets .NET Framework
  4.7.2 and .NET 10, so you can develop and test it on Windows, macOS, and Linux.
- `CustomAlertsExtension.Tests`: The xUnit tests of `CustomAlertsExtension.Core`.
- `build`: The Fallout build.

```mermaid
flowchart LR
    Plugin["Other plugin"]
    subgraph Extension["CustomAlertsExtension"]
        Messaging["AlertMessaging"]
        Bridge["AlertsBridge + AlertsPatches"]
    end
    subgraph Core["CustomAlertsExtension.Core"]
        Handlers["Alert handlers"]
        Store["AlertStore"]
    end
    vatSys["vatSys (Alerts, labels, strips, tones)"]

    Plugin -- activate-alert --> Messaging
    Messaging -- ActivateAlertCommand --> Handlers
    Handlers --> Store
    vatSys -- AddAlert / GetAlerts --> Bridge
    Bridge <--> Store
```
