# Changelog

All notable changes to Alarm Tools for XProtect. Versions follow [Semantic Versioning](https://semver.org/); each release's installer is attached to its [GitHub release](https://github.com/Solutions-Central/Alarm-Tools-for-XProtect/releases). Every release so far is a beta (a GitHub pre-release).

## 1.2.3 — 2026-12-28

### Fixed
- The rule actions were missing from Rules in every earlier release. The Event Server unloads any plugin without an Event Server part of its own, and Alarm Tools had none. It now has one, "Alarm Tools Rule Actions".
- XProtect would not save a rule with an Alarm Tools action ("Value cannot be null"). Each action now has a camera list, shown as &lt;Cameras&gt; in the rule. XProtect requires at least one camera or camera group there, and the action uses those cameras as well as the event's own.
- A rule's clips that a Smart Client leaves out, because its user's roles do not include those cameras, are now counted in the Smart Client's Alarm Tools log, with the reason.
- In the Event Server, rule actions for an Intrusion Central point now use the point's linked cameras. Before, they used none.

## 1.2.2 — 2026-12-28

### Security
- The Smart Client accepts linked cameras, Panel and Area values, and rule actions' export-list clips only from the Event Server. Before, any program signed in to XProtect could send them, which could change what operators see or hide events from a Panel or Area filter. Other plugins' columns and cameras now have to come from an Event Server plugin.

## 1.2.1 — 2026-12-16

### Fixed
- With Alarm Tools on an Event Server, other plugins on that server could stop getting their answers to Smart Clients delivered (XProtect still delivered their messages to every client). Intrusion Central showed "The Event Server stopped answering" a quarter of a minute after each update. In the Event Server, Alarm Tools now connects to XProtect's message bus only when a rule first sends something, and reads its settings only when a rule first needs them, never while the Event Server starts.
- The Event Server no longer writes the shared settings. At start-up, 1.2.0 could take a failed read for "no shared settings yet" and save its own copy over the operators' settings. A Smart Client also no longer does so when the read fails.

## 1.2.0 — 2026-12-08

### Added
- A filter menu for each column other plugins supply (Intrusion Central's Panel and Area), on the alarms and the events list. A later column offers only the values the earlier ones allow, so Area lists the chosen panels' areas. While a choice is set, the list loads its newest 1,000 rows.

## 1.1.0 — 2026-12-08

### Added
- Columns other plugins supply for the alarm and event lists, right after Source (Intrusion Central adds Panel and Area). None are added until a plugin sends some. The message format is in the README, under For plugin developers.

### Documentation
- The README says that installing on the Event Server computer also starts an Event Server that was stopped.

## 1.0.0 — 2026-12-08

First release, for Milestone XProtect 2026 R1.

### Send To
- **Send To** on the Alarm Manager list's right-click menu, for one or many alarms or events: Export List, Evidence Lock…, New Incident…, Existing Incident….
- The same choices in the alarm window, on a **Send To** button beside Print and on its right-click menu.
- Evidence locks with editable cameras, time span and retention, and an optional video restriction.
- Incident Manager incidents: create one with the video, or add the video (and a comment) to an existing one. Shown only when Incident Manager is installed and the role may create incidents.
- A line in the alarm's activity list for each evidence lock or incident made from it.

### Rule actions
- Four XProtect rule actions run by the Event Server: add the event's video to the export list, lock it as evidence, create an incident with it, or add it to the newest incident from the same source.
- Each action runs at most 20 times a minute.

### Alarm list
- Alarms / Events switch, with an optional switch back to alarms when one arrives.
- State and Priority filters, and Hide for messages that are only noise (shown again from the Hidden menu or Settings).
- Text colour rules.
- "(Access Control Events)" left out of the Message column.
- Related cameras in the preview for events from inputs, doors and access control units, including cameras other plugins name for their sources (Intrusion Central's points).
- The Smart Map follows a selected event, as XProtect already does for alarms.

### Settings and installation
- Settings at the bottom of Settings › Alarm Manager, shared by every Smart Client through the management server.
- One MSI for Smart Client, Management Client and Event Server computers; the Event Server is restarted where it is installed.
