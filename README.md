# Alarm Tools for XProtect

Send alarms and events from Milestone XProtect's Alarm Manager straight to where the video needs to go: the export list, an evidence lock, or an Incident Manager incident. It works by hand from the Smart Client and automatically from XProtect rules. It also makes the alarm list easier to work with: switch between alarms and events in one click, colour rows by rules, hide noise, and see a device's linked cameras in the preview.

> **Beta.** Alarm Tools is being tested before its first stable release, so every release is a pre-release. Try it on a test system first, and report problems under [Issues](https://github.com/Solutions-Central/Alarm-Tools-for-XProtect/issues).

**[Download the newest beta installer](https://github.com/Solutions-Central/Alarm-Tools-for-XProtect/releases)** (the top release on the Releases page)

## What it adds

### Send To, in the Smart Client

Right-click one or more alarms or events in the Alarm Manager list and choose **Send To**:

| Choice | What happens |
| --- | --- |
| **Export List** | Each alarm's cameras go on your export list, from a set time before the alarm to a set time after it. |
| **Evidence Lock…** | Opens an evidence lock already filled in. You can change the cameras, the time span and how long it is kept, and add a video restriction at the same time. |
| **New Incident…** | Creates an Incident Manager incident with the video and a description of the alarms. |
| **Existing Incident…** | Adds the video, and optionally a comment, to an incident you pick from the newest ones. |

The alarm window, which opens when you double-click an alarm, has the same choices on a **Send To** button beside Print and on its right-click menu.

When an alarm is locked or sent to an incident, a line is added to its activity list. For example: *"Incident 142 created in Incident Manager with 3 clips."*

The incident choices appear only when XProtect Incident Manager is installed and your role may create incidents.

### Rule actions, for the Event Server

In the Management Client, **Rules** gains four actions. The Event Server runs them for the event that triggered the rule:

- **Alarm Tools: Add the Event's Video (and &lt;Cameras&gt;) to the Export List.** The clips appear on the export list of every Smart Client running Alarm Tools, for the cameras its user's roles include.
- **Alarm Tools: Lock the Event's Video (and &lt;Cameras&gt;) as Evidence.**
- **Alarm Tools: Create an Incident With the Event's Video (and &lt;Cameras&gt;).**
- **Alarm Tools: Add the Event's Video (and &lt;Cameras&gt;) to the Newest Incident From Its Source.** Repeated events from one source go into the same incident until it is older than a time you choose, instead of each starting a new one.

Click **&lt;Cameras&gt;** in the rule to pick cameras or camera groups. XProtect will not save the rule until at least one is picked. The action uses those cameras and the event's own: the camera that raised it, the device's related cameras, or the cameras another plugin links to it (Intrusion Central's points, for example).

Each action runs at most 20 times a minute, so a fault that repeats quickly cannot flood the system.

### The alarm list

![The Alarm Manager's events list with Alarm Tools: Panel and Area filter menus beside Clear filter, the Alarms / Events switch and Hidden menu on the right, row colours, and the Panel and Area columns after Source](docs/images/alarm-list.png)

*The events list with Intrusion Central's Panel and Area columns. The site, point and area names are samples.*

- **Alarms / Events switch** on the right of the bar above the list. When an alarm comes in while the list shows events, it switches back to alarms (this can be turned off in Settings).
- **State and Priority filters** beside XProtect's Clear Filter.
- **Hide**: right-click an alarm or event to hide every one with that message, such as recurring database or maintenance events. The **Hidden** menu, beside the switch, shows them again.
- **Text colours**: rows take the colour of the first rule they match, for example "Message contains Door Forced: Red". Rules are set in Settings.
- **Related cameras in the preview**: selecting an alarm or event from an input, a door or an intrusion point shows the cameras linked to it, not only a camera source.
- **Smart Map for events**: selecting an event moves the Alarm Manager's Smart Map to the event's source. XProtect already does this for alarms whose alarm definition uses Smart Map as its related map.
- **Columns from other plugins**: another plugin can add columns to the lists, right after Source. Intrusion Central adds **Panel** and **Area**. These columns can't be sorted and aren't in XProtect's column chooser.
- **Filter by those columns**: each one also gets a menu beside State and Priority, on the alarms and the events list. Tick one or more panels, then an area (the Area menu lists only the chosen panels' areas). XProtect's query can't select a group of sources, so the other rows are hidden in the list itself; while a choice is set, the list loads its newest 1,000 rows instead of its usual page so that older matches show too.

The list's Message column also leaves out "(Access Control Events)", so access control alarms read "Door Forced Open" rather than "Door Forced Open (Access Control Events)". Only the display changes: filters, sorting and hidden messages still use XProtect's full text.

### Settings

Alarm Tools' settings are at the bottom of **Settings › Alarm Manager** in the Smart Client:

- **Export List:** the video before and after each alarm.
- **Alarm List:** whether the list switches back to alarms when one arrives.
- **Text Colours:** the colour rules.
- **Hidden Messages.**
- **Rule Actions:** how long rule evidence locks are kept, the type of rule incidents, and how long one incident per source is used.

These settings are shared: they are stored on the XProtect management server, so every Smart Client and the Event Server use them, and changes reach the others within a minute. Changing them needs a role that may change shared Smart Client settings.

## Requirements

- Milestone XProtect 2026 R1 servers. Alarm Tools was built against 2026 R1 and tested with the 2026 R1 and 2026 R2 Smart Client; 2026 R2 servers have not been tried yet.
- The Smart Client, the Management Client and the Event Server, all on 64-bit Windows.
- XProtect Incident Manager, for the incident features. Everything else works without it.
- For evidence locks and incidents, the same rights a user needs to create them in XProtect. Rule actions run under the Event Server's own XProtect sign-in, so that account needs these rights too.

## Install

Download `AlarmToolsForXProtect-<version>.msi` from [Releases](https://github.com/Solutions-Central/Alarm-Tools-for-XProtect/releases) and run it on:

1. **Every Smart Client PC that should have Send To.**
2. **The PC with the Management Client.** You need this to choose the rule actions in Rules.
3. **The Event Server.** You need this to run the rule actions. The installer stops the Event Server while it copies the files and starts it again, so it is down for about ten seconds. It also starts an Event Server that was stopped before you ran it. If that one should stay stopped, stop it again afterwards.

The installer puts the plugin in `C:\Program Files\Milestone\MIPPlugins\XpAlarmTools`. If the Smart Client or Management Client is open, the installer asks it to close. Start it again afterwards.

To install silently, for example from a software deployment tool:

```
msiexec /i AlarmToolsForXProtect-1.0.0.msi /qn
```

A newer MSI replaces an older one. To remove Alarm Tools, use **Settings › Apps** in Windows.

## For plugin developers

Another XProtect plugin can tell Alarm Tools about its own event sources, by sending plain-text messages on XProtect's message bus (`MessageCommunication.TransmitMessage`, no destination). Alarm Tools asks for them when a Smart Client starts. Send them from an Event Server plugin: Alarm Tools ignores these messages from anywhere else, since any signed-in program can put messages on the bus. It checks the sending endpoint XProtect stamps on each message (`ExternalMessageSourceEndPoint`), not the sender the program names.

| Message | Request | Text |
| --- | --- | --- |
| `AlarmTools.SourceCameras` | `AlarmTools.SourceCamerasRequest` | `v1`, your plugin's id, then one line per source: `source\|camera,camera` |
| `AlarmTools.SourceColumns` | `AlarmTools.SourceColumnsRequest` | `v1`, your plugin's id, the column titles separated by `\|`, then one line per source: `source\|value\|value` |

Ids are GUIDs with dashes; a source is the event source's object id. In titles and values, write `\` as `\\`, `|` as `\|` and a line break as `\n`. Each message is your whole list and replaces the one before. The formats are in [SourceCameras.cs](src/XpAlarmTools.Core/SourceCameras.cs) and [SourceColumns.cs](src/XpAlarmTools.Core/SourceColumns.cs).

## Logs

| Where | Log |
| --- | --- |
| Smart Client | `%LocalAppData%\XpAlarmTools\logs\SmartClient.log` |
| Management Client | `%LocalAppData%\XpAlarmTools\logs\ManagementClient.log` |
| Event Server | `%ProgramData%\XpAlarmTools\logs\EventServer.log` |

## Compatibility

XProtect has no supported way for a plugin to add to the Alarm Manager's list, its alarm window or its settings page, or to reach Incident Manager. Alarm Tools therefore finds those parts of the Smart Client as they are built, and Incident Manager through its own plugin. Each part checks that what it expects is there and adds nothing otherwise. A future XProtect version may still change those parts, so try a new XProtect version on a test system with Alarm Tools before upgrading production.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
.\build.ps1          # build, test, stage the plugin in artifacts\plugin\XpAlarmTools
.\build.ps1 -Msi     # ... and build artifacts\msi\AlarmToolsForXProtect-<version>.msi
```

To publish a release, push a tag such as `v1.0.0`. GitHub Actions builds that version and attaches the MSI to a new release.

## License

[MIT](LICENSE) © Solutions Central. What changed in each version is in the [changelog](CHANGELOG.md).

---

Milestone and XProtect are trademarks of Milestone Systems A/S.
