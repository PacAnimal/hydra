# Hydra — Configuration Reference

See the [project README](../README.md) for installation and a quick-start guide.

**Contents**

- [Requirements](#requirements)
- [Config file location](#config-file-location)
- [Terminal control center](#terminal-control-center)
- [Config fields](#config-fields)
- [Screen layout](#screen-layout)
- [Dead corners](#dead-corners)
- [Multi-monitor](#multi-monitor)
- [Screen definitions](#screen-definitions)
- [Network-aware config](#network-aware-config)
- [Hotkeys](#hotkeys)
- [Clipboard sync](#clipboard-sync)
- [File transfer](#file-transfer)
- [Screensaver sync](#screensaver-sync)
- [System sleep](#system-sleep)
- [Remote-only mode](#remote-only-mode)
- [Networking with Styx](#networking-with-styx)

---

## Requirements

- .NET 10
- **macOS**: Accessibility permission (System Settings → Privacy & Security → Accessibility)
- **Linux (with display)**: X11 with XInput2; the OSD needs `libcairo2` (`libcairo.so.2`); without it Hydra runs with no OSD and logs a warning at startup
- **Linux (Wayland)**: through the XDG desktop portals (InputCapture on a master, RemoteDesktop on a slave, or wlroots virtual input where the portal has no RemoteDesktop) and libei; `libei` (`libei.so.1`), `libffi` (`libffi.so.8`) and `libxkbcommon` installed. Supported: GNOME 46+ and KDE Plasma 6.1+ (master and slave); Hyprland as master and slave: a master through `xdg-desktop-portal-hyprland` 1.5+'s InputCapture, a slave through the compositor's wlroots virtual pointer and keyboard (`zwlr_virtual_pointer_manager_v1`, `zwp_virtual_keyboard_manager_v1`), since its portal has no RemoteDesktop; that needs `libwayland-client` (`libwayland-client.so.0`), types with the keyboard layout set in Hyprland and asks no permission. On GNOME and KDE the first start shows the desktop's permission dialog; Hyprland asks none, master or slave. Hydra writes a hidden desktop entry, `~/.local/share/applications/org.cathedral.Hydra.desktop` (under `$XDG_DATA_HOME` when set), so the portal knows the app: its permissions and the hotkeys at home need it. On a master whose portal has InputCapture version 2, and on every slave, Hydra keeps the grant's restore token in `.hydra-portal.json` beside `hydra.conf`, so later starts restore it without asking; GNOME 46-48 ship InputCapture version 1, which shows the dialog on every master start and offers no portal clipboard. No `input` group is needed, except on a Hyprland master for every hotkey at home but a monitor switch to a remote (see [Hyprland hotkeys](#hyprland-hotkeys)). The clipboard goes through the portal, or `wl-clipboard` (`wl-copy`/`wl-paste`) when the portal offers none. See [Wayland limitations](#wayland-limitations)
- **Linux (headless/console)**: `remoteOnly: true` in config; user must be in the `input` group (`sudo usermod -aG input $USER`) for `/dev/input/event*` access; `libxkbcommon` installed (`apt install libxkbcommon0`)

### Wayland limitations

- A GNOME or KDE slave types only characters on its keyboard layout, including ones the layout's dead keys compose (é as ´ then e on a German layout); anything else is dropped. A Hyprland slave types any character.
- A master sees keys at home only through hotkeys, which need the desktop's GlobalShortcuts portal; without one the hotkeys work only on a remote screen. At home only the cursor lock, slave lock, copy-files and paste-files hotkeys work. A Hyprland master that can read `/dev/input` reads them from the keyboards, and every hotkey except a monitor switch to a remote works at home; see [Hyprland hotkeys](#hyprland-hotkeys).
- A Hyprland master reading the keyboards sees keys typed at home even while the screen is locked or another VT or seat is active: nothing is forwarded to a slave from home, but a cursor-lock or slave-lock hotkey can be triggered from the lock screen.
- Modifiers held across a return are not carried home: one pressed during a visit was never seen at home, so pressing a hotkey's last key again there does nothing until its modifiers are pressed again.
- A click made just after returning to a Wayland master, before the desktop has handed the pointer back, can be lost: the app sees only its release.
- A master starts a visit only when the pointer crosses a screen edge: the monitor-switch hotkeys cannot leave it for a remote, and `remoteOnly` is refused at startup.
- On a Hyprland master a drag is not carried across the edge: the visit ends as the button is released, and the pointer stays at home by the edge, ready to cross again. `xdg-desktop-portal-hyprland` stops sending input after a capture that began with a button held.
- No window focus on a monitor switch, no screensaver sync, and a slave sees no local input to count as activity.
- If a visit ends before Hydra has taken over the master's clipboard (it never takes over a password manager's copy), or the slave's copy is of another kind (text vs image) than what the master's clipboard held at that visit, that copy can't be written after the return, and Hydra shows "Clipboard Transfer Failed". Formats the master's clipboard didn't hold then are dropped.
- `hideCursor` has no effect.
- The OSD needs `libcairo.so.2`. KDE, Hyprland and Sway show it on their layer shell (with `libwayland-client.so.0`). GNOME has no layer shell, so it shows there through XWayland. A GNOME session without XWayland shows none, and logs its notices only.
- Scroll speed is tuned on GNOME (mutter); on a KDE or Hyprland master a wheel notch may scroll a remote screen faster or slower.
- Screens are named after the compositor's outputs (`DP-1`, `HDMI-A-1`, …), as `screenDefinitions` and neighbour rules match them; a screen with no output to match is reported as `zone-0`, … (master) or `region-0`, … (slave).
- The `screenCount` condition (and a slave's dormancy, which rests on it) counts the compositor's outputs, or XWayland's screens when the compositor cannot be asked.

### Hyprland hotkeys

`xdg-desktop-portal-hyprland` does not bind Hydra's hotkeys itself, so a Hyprland master reads the hotkeys at home from the keyboards instead (without a grab, so the desktop still gets every key), and every hotkey except a monitor switch to a remote works at home. That needs read access to `/dev/input`, e.g. the user in the `input` group; Hydra logs `Hotkeys at home: read from the keyboards (evdev)` when it has it. Reading the keyboards means Hydra sees every key typed on the machine, the lock screen included, though it only acts on its hotkeys and sends nothing from home to a slave; set `readKeyboardsForHotkeys: false` in the profile (default: `true`) to leave `/dev/input` alone and have the portal serve them instead. Without read access, or with that setting off, the portal serves the hotkeys at home, and they work there only once bound in Hyprland's config. Hydra then warns at startup with the lines to add, in both forms. It warns even when they are already bound, since the portal never reports a shortcut's keys. For the default hotkeys, on Hyprland 0.56 and later, in `hyprland.lua`:

```lua
hl.bind("CTRL + ALT + SUPER + K", hl.dsp.global("org.cathedral.Hydra:ToggleCursorLock-0"))
hl.bind("CTRL + ALT + SUPER + L", hl.dsp.global("org.cathedral.Hydra:LockSlaves-0"))
hl.bind("CTRL + ALT + SUPER + C", hl.dsp.global("org.cathedral.Hydra:CopyFiles-0"))
hl.bind("CTRL + ALT + SUPER + V", hl.dsp.global("org.cathedral.Hydra:PasteFiles-0"))
```

On older Hyprland, in `hyprland.conf`:

```
bind = CTRL ALT SUPER, k, global, org.cathedral.Hydra:ToggleCursorLock-0
bind = CTRL ALT SUPER, l, global, org.cathedral.Hydra:LockSlaves-0
bind = CTRL ALT SUPER, c, global, org.cathedral.Hydra:CopyFiles-0
bind = CTRL ALT SUPER, v, global, org.cathedral.Hydra:PasteFiles-0
```

Each shortcut is named after its action and its place in that action's list of hotkeys (`-0` for the first, `-1` for the second, …). On a remote screen the hotkeys work without these lines.

## Config file location

Hydra first looks for `hydra.conf` next to the running binary, then in the current working directory. Pass `--config` (or set the `CONFIG` environment variable) to use an explicit path:

```bash
./hydra --config /path/to/hydra.conf
CONFIG=/path/to/hydra.conf ./hydra
```

`--config` may stand before or after `tui` and `pair`. With `--install`, the macOS LaunchAgent or Windows service is registered to run that config; without it, the installed copy uses the `hydra.conf` beside its binary. Unknown arguments are refused rather than ignored.

## Terminal control center

Run the TUI in a separate terminal while Hydra is running:

```bash
./hydra tui
./hydra tui --config /path/to/hydra.conf
```

`--config` must identify the same canonical config path as the daemon you want to manage. The TUI connects through a local-only Unix socket on macOS/Linux or a restricted named pipe on Windows; it does not expose a network management port. This listener is on by default; set `"managementListener": false` in `hydra.conf` to disable it on a machine where local/remote management is never wanted — `hydra tui` then has nothing to connect to. `hydra pair` is unaffected: it writes its one-time code straight to the sidecar file, without going through this listener.

The views provide runtime status, the exact interface and socket selected by the live relay connection, the actual inbound interface for clients of an embedded relay, relay traffic counters, known peers and screens, bounded live logs, configuration editing, diagnostics, and keyboard help. Runtime controls include relay reconnect, confirmed Hydra restart, and confirmed Hydra shutdown; after shutdown is confirmed, **Start Hydra** becomes available. The configuration view has **Form** and **Text** modes; the active mode and form section use a persistent accent colour that is independent of keyboard or mouse focus. Form mode divides global, profile, relay, and behaviour settings into separate sections; Text mode exposes the complete JSON including hosts, neighbours, and screen definitions. Empty optional form fields show their effective inherited/default value beside the field without writing that value into the configuration. Hovering an option or moving keyboard focus to it updates the help panel at the bottom. Profile navigation is disabled at the first/last profile and when only one profile exists. Switching modes round-trips through the same document and preserves fields not shown by the form. The view uses Hydra's canonical parser and validator, detects external file changes, and writes through a validated sibling temporary file before replacing the original. **Save** changes the file only; **Save & Restart** also asks the running daemon to restart. Accepted save, reconnect, restart, and shutdown actions report progress and completion in the bottom activity line instead of blocking the refreshed UI behind a success dialog.

The Overview tab also provides a confirmed **Shutdown Hydra** action. On macOS, shutdown unloads but preserves the current LaunchAgent so its `KeepAlive` setting does not immediately relaunch Hydra. Windows service-managed sessions must instead be stopped through Windows Services or an elevated terminal.

After the TUI confirms shutdown, **Start Hydra** becomes available. It starts the installed macOS LaunchAgent when available — refusing, with a message, if that agent was installed for a different config than the TUI's — or launches the current executable directly with the selected configuration. A generic management connection failure does not enable Start because Hydra may still be running.

When a relay hostname resolves to addresses reachable through more than one interface, Hydra tries addresses in the operating system's configured network preference order before falling back to the remaining addresses. It follows Network Service Order on macOS, connected-interface metrics on Windows, and default-route metrics on Linux. If preference discovery is unavailable, Hydra preserves the resolver's address order and still attempts every resolved address.

Passwords and `networkConfig` values use secret fields in Form mode and are masked by default in Text mode. Revealing them in Text mode displays the real values in the terminal, so avoid doing that in a recorded or shared session. When the daemon is unavailable, configuration read, validation, and save continue to work offline; live status and runtime controls are disabled unless this TUI just confirmed a shutdown and can safely offer **Start Hydra**.

### Pairing and managing a remote peer

Remote management is opt-in per machine. On the peer to manage, generate a single-use code locally:

```bash
./hydra pair
./hydra pair --config /path/to/hydra.conf
```

The code expires after 10 minutes. In the controlling TUI, open **Remote**, enter the peer's Hydra host name and code, and select **Pair**. Pairing creates a separate management credential in `.hydra-management.json` beside `hydra.conf`; the ordinary shared relay configuration does not grant remote-admin rights. The sidecar contains secrets and is written with user-only permissions: mode 0600 on Unix-like systems, and on Windows a DACL that inherits nothing and grants only the account that wrote it, SYSTEM and Administrators — plus, when the service (SYSTEM) writes it, the user signed in at the console, so an unelevated `hydra pair` run by that user can use it too. Hydra re-stamps that grant whenever a user signs in at the console, and never while nobody is signed in, so the user who signs in is covered within a moment of reaching their desktop. Run as any other account, `hydra pair` cannot read a sidecar the service wrote and says so; run it from an elevated terminal, or restart the Hydra service and run it as the console user. A `.hydra-management.lock` coordinates updates from the running daemon and the `pair` command; it holds no secrets, and is user-only on Unix-like systems while on Windows it takes the directory's permissions. Do not copy either file into source control or diagnostics.

After pairing, **Load Config** fetches a source-redacted document: `password` and `networkConfig` values never leave the peer. Unchanged placeholders are restored on the peer before validation or apply. **Save & Apply** stages the candidate, preserves the last-known-good configuration, and restarts Hydra. The controller confirms only after the peer reconnects and reports the expected revision. Without confirmation within 90 seconds, Hydra restores the backup and restarts automatically; expired transactions are also recovered before normal config bootstrap when the candidate is invalid.

Remote changes to the machine name, forced/conditional profile selection, relay credentials, or embedded-relay settings are refused in this version. Make those changes locally because they can remove the relay path needed to confirm or recover a remote apply. A machine with no usable Hydra configuration also requires initial local, SSH, MDM, or other out-of-band provisioning before it can join the relay and be paired.

Use `Esc` to close the TUI. It does not change Hydra's running state.

## Config fields

**Root-level** (global, apply to all profiles):

- `name` — this machine's name on the network. Optional — defaults to the machine's hostname without domain. Must match one of the host names for the master to identify its own screen. Cannot contain `:`, which is reserved for monitor numbers (`laptop:1`).
- `logLevel` — `trce`, `dbug`, `info`, `warn`, `fail`, or `crit`
- `logFile` — path to a file where log output is also written (in addition to the console); relative paths are resolved from the config file's directory (default: none)
- `sessionLogFile` — Windows service mode only: path to a file where the session child's log output is written. The service spawns a child process in the interactive session to run the input hooks and the relay, so this is the log that records what actually happened. Defaults to `logFile` with a `.session.log` extension, so it is only worth setting to move it elsewhere.
- `logTruncate` — if `true`, truncate `logFile` and `sessionLogFile` to 0 bytes on each startup so they don't grow unbounded (default: `false`)
- `logMaxSize` — how large `logFile` and `sessionLogFile` may grow before they are cut down, as a size (`"10 MiB"`, `"512 KB"`; `KB` is 1000 bytes and `KiB` 1024, and a lowercase `b`, bits, is refused) or a number of bytes; `0` or `null` never cuts (default: `"10 MiB"`)
- `logHistory` — how many cut-off log files to keep beside the log. A full log becomes `hydra.log.1`, the older ones moving up to `.2`, `.3`… into the first free number, and the oldest is dropped once all are taken; any numbered past `logHistory`, from a larger one before, are deleted at the log's first write. `0` keeps no history and trims the log in place instead (default: `1`)
- `logTrimPercent` — with `logHistory` at `0`, how much of a full log to cut from its start, 1 to 100, rounded up to a whole line; `100` empties it (default: `50`)
- `autoUpdate` — `false` to disable automatic updates
- `updateChannel` — `stable` (default) follows full releases; `edge` follows only prereleases built from the `edge` branch, never a full release, even a higher-numbered one. Testing ground only: switching back to `stable` does not downgrade, it waits for the next stable release
- `lockFile` — path to a lock file to prevent multiple instances (default: none)
- `profile` — force the named `profileName` regardless of conditions; intended for diagnosis and controlled overrides
- `debugShield` — enable verbose cursor-shield diagnostics (default: `false`)
- `debugMouse` — enable verbose mouse-routing diagnostics (default: `false`)
- `managementListener` — `false` to disable the local management socket/named pipe that `hydra tui` connects to (default: `true`)
- `profiles` — array of profile objects (see below); at least one required

**Per-profile** (inside a `profiles` entry):

- `profileName` — name for this profile, logged at startup so you know which one is active (no duplicates allowed)
- `mode` — `Master` or `Slave`
- `networkConfig` — base64 relay config string from the Styx web UI; use this to connect to a standalone Styx server
- `embeddedStyx` — connect to a Styx server using plain-text credentials: `{ "server": "https://<host>:<port>", "password": "<password>" }` — a more readable alternative to copying the base64 `networkConfig` blob. Always TLS: an address with no scheme means `https://`, and `http://` is refused
- `embeddedStyxServer` — run a Styx relay server embedded inside this Hydra process: `{ "port": <port>, "password": "<password>" }` — useful for home setups where you don't want a separate Styx container; the machine running this automatically connects to its own server, and other machines connect to it using `embeddedStyx`
- `hosts` — list of host entries for the neighbour graph (master only; slaves don't need this)
- `screenDefinitions` — per-screen scale config (slave only; reported to master via ScreenInfo)
- `mouseScale` — fallback cursor speed multiplier for all screens on this slave (slave only)
- `relativeMouseScale` — fallback relative-mode speed multiplier for all screens on this slave; falls back to `mouseScale` when omitted (slave only)
- `hideCursor` — hide the master's local cursor while it is inactive or routed remotely; an inactive cursor is hidden where it is and reappears there (master only; default: `false`)
- `deadCorners` — pixel dead zone at screen corners where transitions are blocked (default `0`, `50` is a reasonable starting value). Scaled by the screen's mouseScale. Can also be set per-host to override.
- `maxMouseHz` — how many mouse updates a second the master sends to a slave (master only; default `125`, range `1`–`1000`). This also sets how long raw samples are coalesced before they are processed, so the two stay in step. **Raising it costs CPU on the master**: a mouse commonly reports up to 1000 samples a second, and each one sent is a relay message. The ceiling is that rate — at `1000` every sample such a mouse reports is already sent on its own. Rates that do not divide 1000 evenly land on the next rate up, because the interval is whole milliseconds (`300` gives a 3ms interval, so 333 Hz).
- `hotkeys` — rebind Hydra's hotkeys, as action name to an array of chords (master only; see [Customising hotkeys](#customising-hotkeys))
- `remoteOnly` — `true` to forward all input to remote machines immediately at startup, with no local screen involved (see [Remote-only mode](#remote-only-mode))
- `clipboardSync` — `Hydra` uses Hydra's cross-platform clipboard protocol (default). `System` makes a macOS master stand down for macOS peers so Universal Clipboard can operate without competing pasteboard writes; Hydra continues syncing with Windows and Linux peers. `Off` shares no clipboard and no files with any peer, in either direction, on a master or a slave (see [Turning clipboard and file sharing off](#turning-clipboard-and-file-sharing-off)).
- `syncScreensaver` — `false` to disable screensaver synchronisation (default: `true`)
- `allowSystemSleep` — `true` lets the operating system's normal idle policy put this machine fully to sleep. Hydra stops treating background peer activity as local activity, leaves the relay when a screen-count condition no longer matches, and closes the relay before OS suspend (default: `false`).
- `screenLockPropagation` — propagate a Mac/Windows master's local lock to connected slaves (master only; default: `false`)
- `accelerateMouseWheel` — apply the platform wheel-acceleration behavior (default: `true`)
- `readKeyboardsForHotkeys` — on a Hyprland master, read the hotkeys at home from the keyboards in `/dev/input`; `false` uses the desktop's GlobalShortcuts portal instead, as when `/dev/input` cannot be read (see [Hyprland hotkeys](#hyprland-hotkeys)). No effect on other desktops or on slaves (default: `true`)
- `injectedInputReturnsHome` — on an X11 master, pointer input another program injects into this display (XTest: a VNC server such as x11vnc, or `xdotool mousemove`/`click`) is someone at this machine. During a visit it brings the cursor home to where it points and is not forwarded; the click or scroll that does so is lost. At home it moves the pointer but crosses no edge to a remote. Someone using this machine through VNC then gets its desktop, not the remote the cursor was on. Injected keys are not affected, so xcape, espanso and keep-awake scripts still type wherever the cursor is. `false` treats injected pointer input as the user's own, for a script that moves the cursor across or on a remote through this master. No effect on other platforms or on slaves (default: `true`)
- `invertScrollX` / `invertScrollY` — flip horizontal or vertical scrolling from every master before this machine injects it, whatever either side's platform (slave only; default: `false`). Horizontal scrolling already crosses between macOS and other platforms the right way round, so these are for taste, or for a device that reports one axis backwards
- `macScrollLines` — the lines one wheel notch scrolls on this Mac, 1 to 10 (macOS slave only; default: `1`). macOS apps scroll by what the event carries, while Windows and X11 apps scroll 3 lines per click themselves, so `3` matches what a notch scrolls there. It scales every scroll this Mac injects, smooth (trackpad) scrolls from a Mac master included. On other slaves it has no effect
- `modifierNumLock` — the NumLock a keypad key crosses with while Super, Control or Alt is held, whatever the master's own NumLock says: `true` types its digit (`KP_4`), `false` its navigation key (`KP_Left`; the decimal key becomes `KP_Delete`, and a keypad comma key that NumLock does not change, as on ABNT2 and JIS keypads, is left alone, except on a headless Linux master, whose own NumLock-off already sends that key as `KP_Delete`). A key keeps it through its repeats and release, whichever is let go first, and keys pressed without those modifiers are untouched. For keypad shortcuts on a slave (window tiling on Super+keypad) that should work with NumLock either way. A macOS master's keypad always types digits, so only `false` changes anything there. Hotkeys (`hotkeys`) see the key as this makes it, so bind the form the setting gives: `Super+KP_4` under `true`, `Super+KP_Left` under `false`, and either fires whatever NumLock says (master only; default: `null`, which leaves the keypad alone)
- `conditions` — optional object; if set, this profile only activates when **all** specified conditions are met (see [Network-aware config](#network-aware-config))
  - `ssid` — activates when connected to this WiFi network name (case-insensitive)
  - `screenCount` — activates when exactly this many screens are connected (integer ≥ 1)
  - `isPluggedIn` — `true` activates when on AC power; `false` activates when on battery
  - `address` — activates while this machine has this IP address (`"192.168.1.7"`) or one in this network (`"192.168.1.0/24"`, IPv4 or IPv6)
  - `gatewayMac` — activates behind the router with this MAC address (`"a4:91:b1:0c:22:7e"`)
  - `wired` — `true` activates while a network cable is connected; `false` while none is

## Screen layout

Each entry in `hosts` represents one machine. Declare your neighbours by direction:

```json
{
  "name": "laptop",
  "neighbours": [
    { "direction": "right", "name": "desktop" },
    { "direction": "up",    "name": "tv-box"  }
  ]
}
```

Supported directions: `left`, `right`, `up`, `down`.

**Neighbour options**:

| Field | Default | Description |
|-------|---------|-------------|
| `direction` | required | Which edge of this host triggers the transition |
| `name` | required | Target host name. Like every host name it cannot contain `:`, which is reserved for monitor numbers |
| `mirror` | `true` | Auto-create the reverse mapping on the target host (skipped if the reverse already exists) |
| `sourceStart` | `0` | Start of the source edge range (0–100%), inclusive |
| `sourceEnd` | `100` | End of the source edge range (0–100%), inclusive |
| `destStart` | `0` | Start of the destination edge range (0–100%) |
| `destEnd` | `100` | End of the destination edge range (0–100%) |
| `sourceScreen` | `null` | Restrict to a specific local screen — match by `screenName`, `displayName`, `output`, or `platformId`. Unset, the screen(s) on the host's outer edge in that direction |
| `destScreen` | `null` | Target a specific screen on the remote host — same identifiers as `sourceScreen`. Unset, a screen on the destination host's edge facing the source (the edge you enter through) |

**Range-based neighbours** let you split an edge to route to different hosts depending on where the cursor crosses:

```json
{
  "name": "laptop",
  "neighbours": [
    { "direction": "right", "name": "workstation", "sourceStart": 0,  "sourceEnd": 50  },
    { "direction": "right", "name": "monitor-host", "sourceStart": 50, "sourceEnd": 100 }
  ]
}
```

When cursor crosses the right edge in the top half (0–50%), it goes to `workstation`; bottom half goes to `monitor-host`.

**Neighbours are mirrored by default** — declaring that `laptop` has `desktop` to the right automatically creates the reverse: `desktop` has `laptop` to its left. You only need to declare one side. Both sides can still be declared explicitly if needed (the mirror is skipped if the reverse already exists).

**Missing hosts**: if a peer is offline, Hydra skips through to the next machine in the same direction (if configured). This lets you maintain a logical layout even when a machine in the middle of the chain is down.

## Dead corners

`deadCorners` defines a pixel dead zone at each corner of the screen where outbound transitions are blocked, regardless of neighbour config. The value is in pixels — `50` means the cursor must be more than 50 pixels away from a corner to trigger a transition. The pixel value is multiplied by the screen's `mouseScale` setting, so a high-DPI screen with `mouseScale: 2` and `deadCorners: 50` gets an effective 100-pixel dead zone.

Set at the profile level to apply to all hosts:

```json
{
  "profiles": [
    { "mode": "Master", "deadCorners": 50, "hosts": [...] }
  ]
}
```

Override per-host (takes precedence over the profile value):

```json
{
  "hosts": [
    {
      "name": "laptop",
      "deadCorners": 80,
      "neighbours": [...]
    }
  ]
}
```

Transitions into a host through a corner are unaffected — dead corners only block outbound transitions.

## Multi-monitor

Local screens are **auto-detected from the OS** — no config is required. On startup, Hydra logs all detected screens with their identifiers:

```
Local screens: 2
  Screen 0: {"screenName":"laptop:0","displayName":"Built-in Retina Display","platformId":"1"}
  Screen 1: {"screenName":"laptop:1","displayName":"DELL U2720Q","output":"HDMI-1","platformId":"2"}
```

Use these identifiers in `sourceScreen`/`destScreen` to target specific monitors in neighbour rules, and in `screenDefinitions` to set per-screen options. Only non-null properties are shown — `output` is omitted on platforms that don't expose connector names.

## Screen definitions

`screenDefinitions` is **slave only**. The slave reports its screen layout and scale settings to the master at connection time; the master applies the scale when routing cursor movement to that slave's screens.

Each entry specifies one or more match criteria — all specified criteria must match (case-insensitive). Use the identifiers shown at startup to build match entries.

```json
{
  "profiles": [
    {
      "mode": "Slave",
      "mouseScale": 1.5,
      "screenDefinitions": [
        { "displayName": "DELL U2720Q",             "mouseScale": 1.5 },
        { "displayName": "Built-in Retina Display", "mouseScale": 1.0 },
        { "outputName": "HDMI-1",                   "mouseScale": 0.8 }
      ]
    }
  ]
}
```

| Field | Default | Description |
|-------|---------|-------------|
| `displayName` | — | Match by display/monitor name (e.g. `"DELL U2720Q"`) |
| `outputName` | — | Match by output connector name (e.g. `"HDMI-1"`) |
| `platformId` | — | Match by platform-specific ID |
| `mouseScale` | — | Cursor speed multiplier on this screen; overrides the profile-level `mouseScale` |
| `relativeMouseScale` | — | Relative-mode speed multiplier on this screen; overrides profile-level `relativeMouseScale` |

The profile-level `mouseScale` sets the ordinary fallback multiplier for all screens on this slave. `relativeMouseScale` sets the relative-mode fallback and itself falls back to `mouseScale`. Per-screen values override their corresponding profile values. If no applicable value is set, the multiplier defaults to `1.0`.

At least one match field must be set per `screenDefinitions` entry.

## Network-aware config

If you move your machine between networks (e.g. home vs. office), add multiple profiles to `hydra.conf`, each gated on the current network. Hydra picks the matching profile and restarts automatically when the network changes. If no profile matches — for example, you're at a coffee shop — Hydra idles silently. This is intentional: there are no machines to connect to anyway.

Each profile has a `profileName` — logged at startup so you always know which profile is active.

- `conditions: { "ssid": "..." }` — activates when connected to the named WiFi network (case-insensitive)
- `conditions: { "screenCount": 2 }` — activates when exactly 2 screens are connected
- `conditions: { "isPluggedIn": true }` — activates when on AC power; `false` for battery-only
- `conditions: { "address": "10.20.0.0/16" }` — activates while any interface has an address in that network. A bare address (`"192.168.1.7"`) matches only itself, which suits a static IP. A network with bits set past its prefix (`"192.168.1.7/24"`) is refused, since it could mean either
- `conditions: { "gatewayMac": "a4:91:b1:0c:22:7e" }` — activates behind the router with that hardware address. This is the way to tell networks apart over a cable, and also over Wi-Fi: two homes both on `192.168.1.x` behind a `192.168.1.1` have different routers. Find it with `arp -n 192.168.1.1` (macOS, Linux) or `Get-NetNeighbor 192.168.1.1` (Windows), with your gateway's address; once a profile uses `gatewayMac`, Hydra logs the current one (`Network links: …, gateway MAC …`). Dashes and dropped leading zeros (`a4:91:b1:c:22:7e`, as macOS's `arp` prints them) are accepted
- `conditions: { "wired": true }` — activates while a physical wired interface has a link (a cable plugged in at both ends), whether or not the address is on it or on a bridge it belongs to; `false` while none has. Wi-Fi, bridges, VPNs and virtual machines' adapters (Docker, Hyper-V's vEthernet, the Thunderbolt Bridge) are never the wired interface themselves
- Conditions are **AND-ed** — `{ "ssid": "Office", "screenCount": 2 }` requires both to match simultaneously, and `{ "wired": true, "gatewayMac": "a4:91:b1:0c:22:7e" }` means docked at that desk
- No `conditions` (or `{}`) — fallback, activates when no other profile matches

A fallback profile is optional. Without one, Hydra idles when no profile matches — e.g. at a coffee shop.

Rules: at most one fallback, no two profiles with identical condition tuples, no duplicate profile names — validated at startup.

Hydra re-evaluates conditions automatically when the network changes, screens are connected/disconnected, or the power source changes, and restarts with the appropriate profile if needed.

The address and gateway conditions read every interface, so a VPN or a second network adapter adds to what can match rather than hiding the first. Hydra logs the addresses and whether it is wired at startup (`Network links: wired, addresses …`). `gatewayMac` looks at IPv4 default gateways only, and while a gateway's MAC has not resolved, any switch that depends on it waits (a warning says so) while the rest still happen. On macOS the router's MAC is read by Hydra's shield helper, which macOS asks you to allow on the local network the first time a profile uses `gatewayMac`; until it is allowed, the MAC stays unresolved.

**Example — laptop as slave at home, master at work:**

A common setup: at home your stationary desktop controls your laptop (the laptop is a slave). At work, your laptop is docked and controls a dedicated workstation (the laptop is the master).

```json
{
  "name": "laptop",
  "profiles": [
    {
      "profileName": "Home",
      "conditions": { "ssid": "HomeWifi" },
      "mode": "Slave",
      "networkConfig": "<base64 string>"
    },
    {
      "profileName": "Work",
      "conditions": { "ssid": "OfficeWifi" },
      "mode": "Master",
      "networkConfig": "<base64 string>",
      "hosts": [
        {
          "name": "laptop",
          "neighbours": [{ "direction": "right", "name": "workstation" }]
        },
        { "name": "workstation" }
      ]
    }
  ]
}
```

**Example — different layouts for docked vs. laptop-only:**

```json
{
  "name": "laptop",
  "profiles": [
    {
      "profileName": "Office docked",
      "mode": "Master",
      "conditions": { "ssid": "Office", "screenCount": 2 },
      "hosts": [
        { "name": "laptop", "neighbours": [{ "direction": "right", "name": "desktop" }] }
      ]
    },
    {
      "profileName": "Office undocked",
      "mode": "Master",
      "conditions": { "ssid": "Office", "screenCount": 1 },
      "hosts": [
        { "name": "laptop", "neighbours": [{ "direction": "right", "name": "desktop" }] }
      ]
    },
    { "profileName": "Away", "mode": "Slave" }
  ]
}
```

> **macOS note:** Location Services permission is only requested if at least one config uses `conditions`. Hydra never asks for location permission when running with a single unconditional config.

## Hotkeys

By default every hotkey uses **Ctrl+Alt+Super** (Super = ⌘ on macOS, Win on Windows) plus a letter or an arrow. All
of them can be rebound or turned off — see [Customising hotkeys](#customising-hotkeys) below.

| Default hotkey | Action name | Action |
|--------|--------|--------|
| `Ctrl+Alt+Super+K` | `toggleCursorLock` | Toggle cursor lock — lock to current screen, or unlock to roam freely |
| `Ctrl+Alt+Super+M` | `toggleRelativeMouse` | Toggle relative mouse mode on the current remote screen (useful for games) |
| `Ctrl+Alt+Super+C` | `copyFiles` | Copy selected files/folders to Hydra's cross-machine clipboard (macOS, Windows, Linux) |
| `Ctrl+Alt+Super+V` | `pasteFiles` | Paste previously copied files to the current machine |
| `Ctrl+Alt+Super+L` | `lockSlaves` | Lock every connected slave |
| `Ctrl+Alt+Super+Z` | `missionControl` | Send Mission Control to the current remote screen (macOS slave) |
| `Ctrl+Alt+Super+Up` | `switchMonitorUp` | Move to the screen above (see [Switching monitors](#switching-monitors)) |
| `Ctrl+Alt+Super+Down` | `switchMonitorDown` | Move to the screen below |
| `Ctrl+Alt+Super+Left` | `switchMonitorLeft` | Move to the screen on the left |
| `Ctrl+Alt+Super+Right` | `switchMonitorRight` | Move to the screen on the right |

**Lock all slaves:** `Ctrl+Alt+Super+K` sends a lock to every connected slave — the same action `screenLockPropagation` performs when the master's own machine locks. It is the only way to trigger it from a **remote-only master**, which has no screen of its own to lock and therefore never fires the underlying event. It is not gated on `screenLockPropagation`: that setting governs automatic propagation, while the hotkey is an explicit request. A slave that has seen local input more recently than the master still declines to lock, on the assumption that someone is sitting at it.

**Lock in remote-only mode:** since there is no local screen, the lock hotkey acts as a **remote toggle** — behaviour depends on whether the machine has a screen of its own.

- **With a local screen** (a desktop or laptop set `remoteOnly`), the hotkey is a remote/local toggle: press once to pass input through to the physical machine running Hydra, press again to re-lock to remote. The OSD reads `Input: local` / `Input: remote`.
- **Headless** (a Pi with no display), there is nothing to pass input *to*, so the hotkey keeps the meaning it has everywhere else: it confines the cursor to the current remote screen, and pressing it again lets the cursor roam between slaves. The OSD reads `Cursor lock: On` / `Cursor lock: Off`. Before this, unlocking on a headless master handed input to a local screen that did not exist and the keyboard and mouse went dead until the hotkey was pressed again.

### Switching monitors

Hold `Ctrl+Alt+Super` and tap an arrow to move to the next screen that way, whether it is another monitor of the same
machine or another machine. The cursor lands in the middle of that screen (hidden if it is hidden now), and the window
you last worked in there comes forward. The move happens when you let go of the arrow.

When several screens share that edge, a second arrow picks which: hold the first and press a perpendicular one, then
let go of either. `Up` then `Right` goes to a screen along the right third of the top edge; `Right` then `Up` to one
along the upper third of the right edge. A lone arrow aims at the middle third. Whichever screen is closest to the
aimed third is picked, ties going to the left or upper one; with only one screen that way, every combination starting
with that arrow reaches it. An arrow along the same edge (`Up` then `Down`) cancels the move.

The switch moves the cursor even when it is locked to a screen, since it is an explicit request; a mouse button held
on a remote still keeps the cursor there, as at an edge. A remote-only master never lands on its own screens.

Like every hotkey, the chord still reaches the master's own apps while the cursor is at home on macOS and Windows. On a
Mac running Rectangle, `Ctrl+Opt+Cmd+Left`/`Right` is also its "next display" shortcut, so rebind one of the two. On an
X11 master the chords are grabbed while at home; one that another application already holds works only on a remote,
and a warning at startup says so.

**Relative mouse:** relative mode sends mouse deltas instead of absolute coordinates — useful for games or 3D apps that capture the cursor. Toggled per-screen; an on-screen notification confirms the current state. In relative mode the cursor never leaves the screen by an edge: toggle relative mode off, or use a monitor-switch hotkey, to leave.

### Customising hotkeys

`hotkeys` is a **master** profile setting mapping an action name to the chords bound to it. Hotkeys are consumed
on the master before anything is forwarded, so a slave never sees one and setting this on a slave profile does
nothing.

```json
{
  "mode": "Master",
  "hotkeys": {
    "toggleCursorLock": ["Ctrl+Alt+Super+K", "ScrollLock"],
    "toggleRelativeMouse": ["F13"]
  },
  "hosts": [...]
}
```

Each value is an **array**, so one action can have several chords — useful for keeping the default while adding
something reachable one-handed. A listed array **replaces** that action's default entirely: to keep the default
as well, list it, as `toggleCursorLock` does above. Actions you don't mention keep their defaults, and an empty
array, `[]`, turns an action off (logged at startup). A chord bound to two actions stays with the one listed first in
the table above, with a warning.

The monitor switch's directions combine only when their chords share modifiers: `"switchMonitorUp": ["Ctrl+Alt+KP_8"]`
pairs with `"switchMonitorRight": ["Ctrl+Alt+KP_6"]`, but not with the default `Ctrl+Alt+Super+Right`. A direction
that can never pair with a perpendicular one is warned about at startup.

**Writing a chord.** Join parts with `+`, in any order, case-insensitively: `Ctrl+Alt+Super+L`, `cmd+alt+ctrl+l`
and `L+Ctrl+Alt+Super` are the same binding. Modifier names, with aliases:

| Modifier | Accepted names |
|----------|----------------|
| Control | `ctrl`, `control` |
| Alt / Option | `alt`, `opt`, `option` |
| Shift | `shift` |
| Super (⌘ / Win) | `super`, `win`, `windows`, `cmd`, `command`, `meta` |
| AltGr | `altgr` |

**The key itself** is either a single character (`l`, `4`, `/`, `å`) or one of the names in
[Bindable keys](#bindable-keys) below — so `Ctrl+Home`, `Alt+PageDown`, `Win+F1` and `Ctrl+Shift+End` all work.

**Two rules, both enforced at startup:**

- A **named** key may be used on its own — `["ScrollLock"]` is the point of this feature.
- A **single character** may not. Hydra consumes both the press and the release of a hotkey, so `["c"]` would
  stop `c` ever being typed again. Give it at least one modifier.

Modifier keys themselves (`Shift_L`, `Control_R`, `Alt_L`, `Super_L`, `AltGr`) cannot be bound, for the same
reason. `ScrollLock`, `NumLock` and `CapsLock` can — they are toggles, and binding one is a deliberate choice.

A binding Hydra cannot parse is logged as a warning at startup and ignored, and that action keeps its default,
so a typo never leaves an action unreachable or stops Hydra starting. Lock states are not part of a chord:
`Ctrl+Alt+Super+K` still fires with CapsLock on.

### Bindable keys

Names are case-insensitive. Any of them combines with any modifiers.

| Group | Names |
|-------|-------|
| Editing | `BackSpace` `Tab` `Return` `Escape` `Delete` `Insert` |
| Navigation | `Home` `End` `PageUp` `PageDown` `Left` `Right` `Up` `Down` |
| Function | `F1` `F2` `F3` `F4` `F5` `F6` `F7` `F8` `F9` `F10` `F11` `F12` `F13` `F14` `F15` `F16` `F17` `F18` `F19` `F20` |
| Locks | `CapsLock` `NumLock` `ScrollLock` |
| PC extras | `Pause` `PrintScreen` `Menu` |
| Numpad | `KP_0` `KP_1` `KP_2` `KP_3` `KP_4` `KP_5` `KP_6` `KP_7` `KP_8` `KP_9` `KP_Enter` `KP_Add` `KP_Subtract` `KP_Multiply` `KP_Divide` `KP_Decimal` `KP_Equal` `KP_Space` `KP_Tab` |
| Numpad, NumLock off | `KP_Home` `KP_End` `KP_PageUp` `KP_PageDown` `KP_Left` `KP_Right` `KP_Up` `KP_Down` `KP_Begin` `KP_Insert` `KP_Delete` |
| Media | `AudioMute` `AudioVolumeUp` `AudioVolumeDown` `AudioPlay` `AudioStop` `AudioNext` `AudioPrev` |
| System | `BrightnessUp` `BrightnessDown` `Eject` `MissionControl` |
| macOS text | `MoveToBeginningOfLine` `MoveToEndOfLine` |

Punctuation and space can be written literally or by name — the name is clearer, and for `Space` it is the
only way, since a literal space is stripped as padding:

| Name | Key | | Name | Key |
|------|-----|-|------|-----|
| `Space` | space | | `Grave`, `Backtick` | `` ` `` |
| `Plus` | `+` | | `Equal`, `Equals` | `=` |
| `Minus` | `-` | | `Semicolon` | `;` |
| `Comma` | `,` | | `Quote`, `Apostrophe` | `'` |
| `Period`, `Dot` | `.` | | `BracketLeft` | `[` |
| `Slash` | `/` | | `BracketRight` | `]` |
| `Backslash` | `\` | | | |

The modifier keys themselves (`Shift_L`, `Shift_R`, `Control_L`, `Control_R`, `Alt_L`, `Alt_R`, `Super_L`,
`Super_R`, `AltGr`) are not bindable as the key of a chord — use them as modifiers instead.

`Menu` is the Applications or context-menu key found on PC keyboards.

`Pause`, `PrintScreen` and `Menu` are captured and injected natively on Windows and Linux. Apple keyboards have
none of them and macOS has no virtual keycode for any, so a macOS *master* cannot originate them. A macOS
*slave* receives `Pause` and `PrintScreen` as F15 and F13 — the codes a PC keyboard reports on a Mac — and
ignores `Menu`, which has no macOS equivalent at all.

## Clipboard sync

When you move the cursor to a remote machine, Hydra pushes the local clipboard to it. When you move back, the remote clipboard is pulled to the local machine. This happens automatically — no hotkey needed.

For Mac-to-Mac peers already using Apple's Universal Clipboard, set `"clipboardSync": "System"` on the active master profile. Hydra then sends no clipboard hash, push, or pull messages for macOS peers, while retaining its normal clipboard sync for Windows and Linux peers. Hydra cannot detect whether both Macs share an Apple Account or whether Handoff is enabled, so this mode is explicit rather than automatic. It does not disable Hydra's separate file-transfer hotkeys.

### Turning clipboard and file sharing off

Set `"clipboardSync": "Off"` on a profile to keep this machine's clipboard and files to itself. Whichever side sets it, master or slave, no clipboard crosses between them in either direction and the file transfer hotkeys show "File transfer is off" instead of copying or pasting. A slave says so to its master, which then sends it nothing; a master from before this setting still gets nothing from it, as the slave answers its requests without touching the clipboard. Hydra does not read or write the clipboard at all while it is off.

A clipboard holding copied files (from Finder, Explorer or a Linux file manager) is always preserved: Hydra neither treats it as an empty clipboard nor overwrites it with an automatic clipboard transition.

Synced content:
- **Plain text** — all platforms
- **Formatted text (HTML)** — all platforms
- **Formatted text (RTF)** — macOS and Windows; X11 has no standard RTF target, so Linux gets the HTML or plain text
- **Images (PNG)** — all platforms; Windows also handles DIB format for compatibility with legacy apps

Linux also syncs the X11 `PRIMARY` (middle-click) selection, beside the clipboard and independently of it. macOS and
Windows have no such selection, so each keeps one for Hydra: the newest of a selection arriving from Linux and your
own text copies. A text copy on a Mac or Windows machine therefore lands in both the clipboard and `PRIMARY` on
Linux, while between Linux machines the two stay separate. Copies a password manager marks as concealed are left out.

## File transfer

Copy files and folders between machines using the same muscle memory as a local copy/paste.

1. Select files in Finder (macOS), Explorer (Windows) or the file manager (Linux) — including desktop selections
2. Press **Ctrl+Alt+Super+C** — Hydra copies the paths into its transfer buffer and shows a confirmation
3. Move the cursor to the target machine
4. Press **Ctrl+Alt+Super+V** — the files are transferred and placed in the folder currently open in the file manager on the target

The notification shows how many items were copied (e.g. `3 items copied`). Transfers are compressed and verified with a SHA-256 checksum. Only one transfer can be in flight at a time; a progress panel shows speed and allows cancellation. Transfers are aborted automatically if the screensaver activates or the connection drops.

**Platform support:** macOS, Windows and Linux (X11 and Wayland), as a source and as a destination.

On Linux Hydra asks the file manager the way a user would, through the clipboard: the copy hotkey clears the clipboard, presses Ctrl+C and reads the files that land; the paste puts the received files on the clipboard as a cut and presses Ctrl+V, so the file manager moves them into the folder it shows and asks about a name already taken with its own dialog. Either way the clipboard is put back as it was (under wl-clipboard, as the one type it can serve). Received files are staged first in a folder only you can open, under `~/.cache/hydra/incoming` (`$XDG_CACHE_HOME` when set); files no app took within a few seconds are deleted, and a paste that could not be pressed (a key held, the keyboard refused) keeps them there and says so, until a paste a day or more later sweeps them. A master presses only once the cursor is home. Any file manager that copies and pastes files through the clipboard works: Nautilus, Dolphin, Thunar, Nemo, Caja, PCManFM.

- **GNOME and KDE (Wayland) masters** press the keys at home through a RemoteDesktop portal session opened for that press and closed after it, so the first copy or paste asks the desktop's permission once more (GNOME shows its remote control indicator while the keys are pressed). A refused permission says so and is asked again at the next press. There the press borrows that session's own clipboard, since the portal lets a master touch its clipboard at home only through it, so the clipboard is not put back: after a copy the file manager's copy stays, after a paste it is empty.
- **Where the clipboard is wl-clipboard** (a Hyprland or Sway master or slave), the paste goes through `wl-copy`, which serves only the file list, so the file manager copies the files rather than moving them, and the staged copy is left for the sweep.
- **Hydra running as root** stages files only root can read, so a session user's file manager cannot paste them. Run it as the desktop's user.
- The progress panel draws names in the system's one sans-serif font, with no fallback to another, so Chinese, Japanese and Korean names usually show as boxes there unless that font has their glyphs (as under a CJK locale); the files themselves arrive with their names.
- The X11 progress panel never takes the keyboard, so Escape cancels only on Wayland's; its Cancel button works on both.

`"clipboardSync": "Off"` on the master, the source or the target turns file transfer off along with the clipboard (see [Turning clipboard and file sharing off](#turning-clipboard-and-file-sharing-off)).

All transfer topologies work: local → remote, remote → local, and remote → remote (via the relay).

## Screensaver sync

When the screensaver activates on the master, Hydra:
- Returns the cursor to the local screen
- Activates the screensaver on all connected slaves

When the master wakes, it deactivates the screensaver on slaves and restores the cursor to the remote screen it was on before.

Set `syncScreensaver: false` in a profile to disable this behaviour.

## System sleep

Set `allowSystemSleep: true` on a profile when the machine should follow its operating system's normal idle and suspend policy:

```json
{
  "profiles": [
    {
      "profileName": "Home",
      "mode": "Slave",
      "allowSystemSleep": true
    }
  ]
}
```

When enabled, background activity reported by other Hydra peers no longer resets this machine's local idle timer. If the active profile is conditioned on connected displays and those displays sleep or disappear, Hydra leaves the relay instead of remaining remotely wakeable. Immediately before an operating-system suspend, Hydra closes its relay connection; after resume, it reconnects automatically. On macOS, reconnection begins during the early wake phase with short bounded retries, then returns to the normal retry cadence after hardware wake completes.

The pre-sleep notification is provided by IOKit on macOS, power-mode notifications on Windows, and `systemd-logind` on Linux. Linux uses a bounded delay inhibitor while Hydra closes the relay. If the platform notification service is unavailable, Hydra logs a warning and the operating system still controls whether the machine sleeps.

This option intentionally disables Hydra-based remote wake while the machine is asleep. Operating-system wake sources such as Wake-on-LAN, Power Nap, network maintenance, USB devices, and scheduled wakes remain separate system settings. The default is `false`, so the machine stays reachable to Hydra's remote wake.

## Remote-only mode

Remote-only mode turns Hydra into a dedicated input forwarder: 100% of keyboard and mouse input goes to the configured remote machine(s) immediately at startup, with no edge-crossing required. This is useful for setups like a Raspberry Pi as a wireless keyboard/mouse bridge — input is forwarded to a Mac or PC over the network using the Pi's own keyboard layout.

### When to use it

- A headless Linux machine (no monitor, no display server) needs to forward input
- You want a second computer that is always controlled remotely — no toggle, no edge, just instant forwarding
- You want to use a PC keyboard layout on a Mac without installing any software on the Mac (except for Hydra 🙂)

### Configuration

Set `remoteOnly: true` and list the remote host(s). No local entry for the Pi itself is needed.

```json
{
  "name": "pi",
  "profiles": [
    {
      "mode": "Master",
      "remoteOnly": true,
      "networkConfig": "<base64 string>",
      "hosts": [
        { "name": "mac" }
      ]
    }
  ]
}
```

With multiple remote hosts, add neighbours between them so the cursor can transition across hosts:

```json
{
  "name": "pi",
  "profiles": [
    {
      "mode": "Master",
      "remoteOnly": true,
      "networkConfig": "<base64 string>",
      "hosts": [
        {
          "name": "mac",
          "neighbours": [{ "direction": "right", "name": "win" }]
        },
        { "name": "win" }
      ]
    }
  ]
}
```

### Headless Linux (no display server)

On a console-only Linux machine (no `$DISPLAY`), Hydra automatically uses the evdev input subsystem instead of X11. No Xorg or Wayland is needed.

Requirements:
- User must be in the `input` group: `sudo usermod -aG input $USER` (log out and back in for the group change to take effect)
- `libxkbcommon` installed: `sudo apt install libxkbcommon0`
- Set the keyboard layout via `XKB_DEFAULT_LAYOUT` if not `us`, e.g. `XKB_DEFAULT_LAYOUT=gb ./hydra`

> If `$DISPLAY` is set (X11 is running), Hydra uses X11 regardless of `remoteOnly`.

> If no `$DISPLAY` and `remoteOnly` is not set, Hydra exits with an error — it can't capture input without either a display server or remote-only mode.

With no display server there is no OS clipboard, so the master keeps in memory the last copy a slave sent, and hands it to the next slave the cursor visits: a copy still crosses from one slave to another. Nothing on the master itself can paste it, and it is gone when Hydra restarts.

## Networking with Styx

For machines on different networks, **Styx** is a relay server that securely tunnels Hydra connections. You can run Styx as a **standalone** server (Docker or from source) or **embedded** directly inside a Hydra process.

When a relay hostname resolves to addresses reachable through more than one interface, Hydra tries addresses in the operating system's configured network preference order before falling back to the remaining addresses. It follows Network Service Order on macOS, connected-interface metrics on Windows, and default-route metrics on Linux. If preference discovery is unavailable, Hydra preserves the resolver's address order and still attempts every resolved address.

### Embedded Styx

If you don't want to run a separate Styx container, you can embed a Styx server directly inside a Hydra process. This is ideal for home setups where one machine acts as a hub.

**On the machine that hosts the relay** (e.g. your desktop), add `embeddedStyxServer` to your profile. Hydra will start Styx on the specified port and connect to it automatically:

```json
{
  "name": "desktop",
  "profiles": [
    {
      "mode": "Master",
      "embeddedStyxServer": { "port": 5000, "password": "my-secret" },
      "hosts": [
        { "name": "desktop", "neighbours": [{ "direction": "right", "name": "laptop" }] }
      ]
    }
  ]
}
```

On startup, Hydra logs how other machines should connect:

```
Embedded Styx relay on port 5000
Remote hosts can connect with: embeddedStyx: {"server": "https://<your-ip>:5000", "password": "<password>"}
```

**On each other machine** (master or slave), use `embeddedStyx` with your hub's IP and the same password — no need to copy a base64 blob:

```json
{
  "name": "laptop",
  "profiles": [
    {
      "mode": "Slave",
      "embeddedStyx": { "server": "https://192.168.1.10:5000", "password": "my-secret" }
    }
  ]
}
```

The embedded relay speaks only TLS, with no certificate to set up: it makes a new self-signed one on every start, and each machine checks that the relay knows the password before it trusts that certificate or sends anything else.

The `embeddedStyx` property is also an alternative to `networkConfig` for any external Styx server — just point it at the server's `https://` URL and provide the password instead of copying a base64 string. That server needs a certificate your machines already trust, such as one from the reverse proxy in front of it. The password is the relay's `RELAY_PASSWORD`, so this works only while that is set, and everyone connecting this way lands on the same network: anyone who knows the password can reach your machines. To keep groups of machines apart, give each its own `networkConfig` instead.

### Running standalone Styx

Generate the relay's key once, and keep it as a secret:

```bash
docker run --rm ghcr.io/pacanimal/styx:latest keygen
```

A key is 64 random bytes in base64, so any secure generator makes one just as well:

```bash
openssl rand -base64 64 | tr -d '\n'
```
```powershell
$key = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($key); [Convert]::ToBase64String($key)
```

Or set `RELAY_SIGNING_PASSPHRASE` instead of `RELAY_SIGNING_KEY`, and the relay derives its key from that. It must be one line
of at least 64 characters, 16 of them different, and it is only as strong as it is unpredictable: anyone holding a
token can test guesses at it offline, and the same guesses work against every relay. Use a long sentence nobody
has ever written down, a long stretch of random hammering on the keyboard, or best of all a password manager's
generator; never a quotation, a lyric or a name. `docker run --rm -i ghcr.io/pacanimal/styx:latest derive` prints
the key a passphrase gives, reading the passphrase from standard input. [Styx.md](../Styx.md) §13.1 has the rules.

Then run the relay with it, and with a password for creating networks:

```bash
docker run -e RELAY_SIGNING_KEY=<key> -e RELAY_PASSWORD=<password> -p 5000:5000 ghcr.io/pacanimal/styx:latest
```

`RELAY_PASSWORD` also makes the relay accept older configs, and each of those lets whoever holds it guess at the
password offline, so make it long and random.

An existing relay keeps accepting the configs it already issued for as long as `RELAY_PASSWORD` stays set; new
networks are always issued in the newer format. See [Styx.md](../Styx.md) §13 for every setting.

`mint` issues a config offline, from the key alone (`RELAY_SIGNING_KEY`, or `RELAY_SIGNING_PASSPHRASE`), with no relay running and no password:

```bash
docker run --rm -e RELAY_SIGNING_KEY=<key> ghcr.io/pacanimal/styx:latest mint --server https://styx.example.org --sub office --host-prefix office-
```

With `--server` it prints a config string for `networkConfig`; without, only the token. `--sub`, `--host-prefix`,
`--host-not` and `--id` may each be given more than once:

- `--network <uuid>` — the network to mint for, a version-8 UUID; a new one when left out
- `--sub <name>` — a sub-network: machines on different sub-networks of one network cannot see each other
- `--host <name>`, `--host-prefix <prefix>`, `--host-not <name>` — which hostnames the config may log in as
- `--exp <unix seconds>` — when it stops working
- `--id <id>` — a label `RELAY_REVOKED_IDS` can revoke it by
- `--max-length <chars>` — refuse if the token would be longer
- `--encryption-key <key>` — the key machines encrypt their traffic with; a random one when left out
- `--max-blob <bytes>` — refuse if the config string would be larger

[Styx.md](../Styx.md) §14 covers choosing these and the mistakes to avoid.

`styx:latest` is built from `main`; `styx:edge` from the `edge` branch, for trying changes before they ship.

Styx listens on port `5000` by default. Override with `LOCAL_PORT`:

```bash
docker run -e RELAY_SIGNING_KEY=<key> -e RELAY_PASSWORD=<password> -e LOCAL_PORT=8080 -p 8080:8080 ghcr.io/pacanimal/styx:latest
```

Set `LOCAL_ONLY=true` to bind only to `127.0.0.1` and `::1` — useful when running behind a reverse proxy (HAProxy, nginx, Caddy, etc.) that terminates TLS and forwards to localhost:

```bash
docker run -e RELAY_SIGNING_KEY=<key> -e RELAY_PASSWORD=<password> -e LOCAL_ONLY=true -p 127.0.0.1:5000:5000 ghcr.io/pacanimal/styx:latest
```

Or build from source:

```bash
docker build -f Styx/Dockerfile -t styx:local .
docker run -e RELAY_SIGNING_KEY=<key> -e RELAY_PASSWORD=<password> -p 5000:5000 styx:local
```

### Generating a network config

Open `http://<your-styx-host>:5000` in a browser, enter the relay password, and click **Generate**. Copy the config string. This needs the relay started with `RELAY_SIGNING_KEY` or `RELAY_SIGNING_PASSPHRASE` as well as `RELAY_PASSWORD`; without both it creates no networks.

### Connecting Hydra to a standalone Styx server

Add `networkConfig` to `hydra.conf` on both machines. Use the same config string on all machines in a network.

**Master** (`hydra.conf`):

```json
{
  "name": "laptop",
  "logLevel": "info",
  "profiles": [
    {
      "profileName": "Home",
      "mode": "Master",
      "networkConfig": "<base64 string from the Styx web UI>",
      "hosts": [
        {
          "name": "laptop",
          "neighbours": [{ "direction": "right", "name": "desktop" }]
        }
      ]
    }
  ]
}
```

**Slave** (`hydra.conf`):

```json
{
  "name": "desktop",
  "logLevel": "info",
  "profiles": [
    {
      "profileName": "Home",
      "mode": "Slave",
      "networkConfig": "<same base64 string>"
    }
  ]
}
```

- Both machines must use the **same** network config string.
- Traffic between Hydra instances is end-to-end encrypted — Styx only routes opaque bytes.
