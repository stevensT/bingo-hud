# Changelog

All notable changes to Bingo are recorded here.

Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Versioning follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Bingo stays on `0.x` until the app has run reliably through real daily use. Because it reads
two undocumented sources, Claude's usage endpoint, whose payload has drifted before, and Codex's
session logs, anything below `1.0.0` should be treated as liable to break when either changes.

## [Unreleased]

## [0.6.1] - 2027-01-01

Fixes for where the HUD sits when you use more than one monitor, or park it at the edge of the
desktop.

### Fixed
- The HUD now comes up where you left it when that is on a monitor other than the main one.
  Before, Bingo could start with the HUD at the edge of the main monitor instead, even with every
  monitor connected.
- The HUD now goes back to where you left it when a monitor connects after Bingo has started.
  Bingo places the HUD again whenever the monitors change, and the detail panel says so while the
  HUD is away from its spot because that spot's monitor is not connected. Your saved spot is never
  changed by this; only dragging the HUD changes it.
- A HUD parked at the outer right or bottom edge of your desktop now stays there when its text has
  grown since you dropped it. Before, it could come up at the top right of the main monitor
  instead.

## [0.6.0] - 2026-11-11

A fix for Claude readings, released as a minor version because it changes how the usage
endpoint's response is read. 0.5.0 shows "Response unreadable" on any account whose plan reports
a per-model weekly cap; upgrading is the fix.

### Fixed
- Claude readings showed "Response unreadable" once the usage endpoint began reporting a
  per-model weekly cap. The cap names its model in a form Bingo had not seen before, and Bingo
  rejected the whole response, 5-hour and weekly figures included. Bingo now reads that form and
  lists the cap in the detail panel under the name the server gives it, such as "Fable". A cap
  described in any other unfamiliar way still makes the reading unreadable rather than being
  guessed at.

## [0.5.0] - 2026-10-15

Codex usage beside Claude's. A minor release, as every change to how a source is read is: Codex's
session logs are now the second undocumented source Bingo depends on.

### Added
- Codex usage, beside Claude's. Bingo reads the 5-hour and weekly figures Codex records in its
  session logs on this machine, under `.codex` in your user folder or wherever `CODEX_HOME`
  points, and checks them once a minute and on "Refresh now". It makes no network call for
  Codex, does not read Codex's sign-in, and keeps nothing from the logs but the usage figures.
  Codex used in the browser, on another computer or by cloud tasks shows up only after your
  next Codex turn on this machine, and the detail panel says so.
- A Codex reading that is old because Codex has not been used since keeps its colors and says
  when Codex was last used; one Bingo could not read loses its colors and says why. A window
  whose reset has passed shows no figure until Codex records the new one.
- A question on first start, including the first start after upgrading, asking which products
  to show. Products found on the machine start ticked; one not found is marked so but can still
  be ticked.
- "Show Claude" and "Show Codex" in the tray menu, to change that answer later. At least one
  stays on. A product switched off raises no notifications.
- A Codex block in the detail panel, with exact reset times, the age of the reading, the time of
  the last Codex turn, and where the figures come from.
- Codex alerts, on the same thresholds and once-per-window rule as Claude's, and independent of
  them.
- A notice in the detail panel when a settings change could not be saved, naming the file. The
  change still applies until Bingo closes, and the notice clears at the next successful save.

### Changed
- Every HUD line now names its product, as in "Claude 5h" or "Codex Week", Claude's included,
  and the HUD is drawn as one section per product.
- A Codex bar is blue within normal limits, where Claude's is orange. Warning and critical
  colors are the same for both.
- The colored stripe on the HUD's left edge is drawn per product, beside that product's lines,
  rather than once beside them all.
- Every alert notification names its product.
- A settings save that fails because the file is briefly in use is tried once more before
  giving up.

### Fixed
- Upgrading through winget while Bingo is running now closes Bingo, installs, and starts it
  again. Before, the setup could fail to close it and stop with the file in use.
- Running the setup again with "Start Bingo when I sign in" unticked now stops Bingo starting at
  sign-in. Before, the shortcut from an earlier install was left in place.

## [0.4.0] - 2026-10-13

Fixes from a source review of 0.3.0. This is a minor release rather than a patch because one fix
changes how the usage response is read: a known field in the wrong shape is now reported as
unreadable instead of being passed over.

### Added
- A setup program, `Bingo-0.4.0-setup.exe`, beside the standalone executables on the release
  page. It installs for the current user without administrator rights, adds a Start menu entry
  and an entry in Settings > Apps, and can start Bingo at sign-in. Running a newer setup replaces
  the installed version, restarting Bingo if it was running. Uninstalling keeps your settings.

### Fixed
- An account that reports a per-model weekly cap no longer crashes Bingo when that cap runs
  low. Per-model caps stay in the detail panel and do not raise notifications, the same way
  they already did not color the HUD.
- Muting during a poll can no longer crash Bingo.
- "Refresh now" works once two minutes have passed since the last check. Before, after a quiet
  spell it could be refused for up to half an hour. A wait the server asked for, or the backoff
  after a failed check, still applies.
- Alerts already shown, and mutes, are now remembered across a restart on a fresh install, even
  before any setting has been changed.
- A response with a known window in the wrong shape is reported as unreadable. Before, the
  window was dropped and the rest was shown as a complete reading.
- A credential file with an out-of-range expiry no longer stops Bingo. The expiry is treated
  as unknown and the token is still used.
- Hand-edited warning and critical thresholds that round to the same whole number are now
  separate alerts, so the critical alert still fires after the warning.
- Reset times on the far side of a daylight-saving change show the local time on the day of
  the reset, not one hour off.

## [0.3.0] - 2026-10-01

### Changed
- The bar fills in Claude orange while a window is within its normal limits, rather than the
  labels' dimmed white. Warning, critical, and rate-limited colors are unchanged, and a reading
  that can no longer update still draws its bar without color.

## [0.2.0] - 2026-10-01

Display options: a countdown in place of the reset time, and a bar beside each figure.

### Added
- A reset format setting in the tray menu: "Show reset as countdown" replaces the clock-time
  phrase with a short countdown at every distance ("4.5d", "2.3h", "53m"), rounded down to a
  tenth. Off by default; the detail panel keeps the exact times either way.
- A bar setting in the tray menu: "Show bar" draws ten segments beside each window's figure,
  filled to the exact percentage and colored by the same severity as the figure. Off by
  default; a reading that can no longer update draws its bar without color, and a figure over
  100% fills the bar and stops.

### Fixed
- A hand-edited settings file giving the display direction as a number, rather than by name, no
  longer crashes the HUD; the file loads as defaults like any other it cannot read.

## [0.1.0] - 2026-09-22

First release: a Windows HUD that shows Claude Code's session and weekly usage limits.

### Added
- Always-on-top HUD showing the 5-hour and weekly windows, each with its percentage, its
  direction ("used" or "left"), and when it resets.
- Click-through by default; resting the cursor on the HUD briefly makes it clickable, so it can
  be dragged. It snaps to screen edges and remembers where it was left.
- Severity on the HUD: a window's figure turns amber at 25% remaining and red at 10%, magenta
  with the word "limited" when the server is refusing work, and a bar on the left edge shows the
  worst of them. A reading that can no longer update is drawn without color.
- Optional collapse to the single worst window, unless both need attention.
- Detail panel, opened by clicking the HUD: exact reset times, per-model weekly caps where the
  account has any, the reading's age, the app version, and a manual refresh that says why and
  when it will next be allowed if it is refused.
- Tray icon with collapse, display direction, mute, open panel, and quit.
- Desktop notifications at 25% and 10% remaining, at most once per window, surviving restarts and
  rearming when the window resets. Crossings that land together arrive as one notification.
- Adaptive polling between 2 and 30 minutes, faster while Claude Code is writing transcripts,
  backing off on rate limits and honoring `Retry-After`.
- A reading that is no longer current stays on screen marked with its age, and with the reason
  when it cannot update. Sign-in, permission, unreadable, unavailable, and unsupported states each
  say what happened and what to do.
- Reads the token Claude Code already keeps in `~/.claude/.credentials.json`. Bingo never
  refreshes or writes it.
- Two builds, each a single executable: a self-contained one that needs nothing installed, and
  a framework-dependent one for package managers, which needs the .NET 9 Desktop Runtime.
- Capture script for the usage endpoint, writing dated, scrubbed fixtures. First recorded
  fixtures: a successful read and an authentication failure.
- MIT license.
- README covering what Bingo is, how it reads quota, requirements, architecture, and the
  versioning policy.
- Project structure: constitution, quota HUD spec and technical plan.
- Research teardown of three prior-art Claude usage monitors.

### Changed
- Percentages now read as consumed rather than remaining, matching what `/usage` reports.
  The direction is a setting, and the figure states which direction it is in so it cannot be
  read backwards.
- Technical plan revised against a live response. The endpoint no longer returns a top-level
  `status` field; windows and their severities now arrive in a `limits` array, which becomes the
  primary source with the older flat keys kept as a fallback.
- Renamed the project to Bingo. Assemblies and namespaces become `BingoHud.Core`
  and `BingoHud.App`. The "Quota HUD" feature name and its `specs/quota-hud/` path are unchanged —
  that is the feature, not the product.
