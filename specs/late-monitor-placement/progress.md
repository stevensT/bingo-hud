# Late Monitor Placement — Progress

updated: 2027-01-01
status: checks by hand passed; reviewed, with issues #1, #3 and #4 fixed; complete
blockers: none
next_session: release 0.6.1, then the sign-in check: install it and restart

## How it was found

After every sign-in the HUD came back at the left edge of the main monitor, at the height it had
been saved at, instead of at the right edge of the portrait monitor to its left where it had been
dropped. Quitting and relaunching by hand put it back correctly. The settings file held the
dropped position throughout. Windows listed the desk as a 515×1920 strip display at x -1595, a
1080×1920 portrait monitor at x -1080 and the 3840×2160 main monitor at x 0. Startup's rules put a
HUD saved at (-347, 1511) at exactly the reported spot only if the portrait monitor is missing and
the strip display is present.

Baseline before any change: 1747 pass.

## 2027-01-01: the 0.6.1 release

- A patch: bug fixes only, and no source is read differently.
- Still to check once it is installed: restart, and see that the HUD comes up at its saved spot
  after sign-in with no drag.

## 2027-01-01: the reported problem happens without a late monitor

- The installed 0.6.0, opened by hand at 13:44 with all three monitors connected, came up at left 0,
  top 1050. The saved spot was left -408, top 1050, on the portrait monitor, last written at 13:33.
  That is the reported symptom: the main monitor's left edge, at the saved height.
- The likely cause is the one behind issue #1. 0.6.0 placed the HUD in `Loaded` and looked up its
  monitor from the window handle stored in `SourceInitialized`. When `Loaded` comes first the handle
  is zero, the window's corner reads as (0, 0), and the HUD is kept within the monitor there. This
  was worked out from the code and fits what was seen; it was not traced in 0.6.0 itself.
- "How it was found" below says relaunching by hand put the HUD back. It did not this time. Why it
  did then is unknown.
- The new code looks the monitor up from the saved spot, not the handle, so it covers this and a late
  monitor. Relaunches of the fixed build put the HUD back on the portrait monitor. The sign-in check
  with 0.6.1 installed is still the real test.

## 2027-01-01: the checks by hand, and a startup crash

- The first launch of the Debug build crashed before the HUD appeared, and so did the next two:
  `ArgumentException: Hwnd of zero is not valid`, from the change hook attached in `Loaded`.
  `Loaded` can be raised before `SourceInitialized`, where the handle is stored. Logged as issue #1.
  No release carries it.
- Fixed by attaching the hook in `SourceInitialized`. This replaces the Phase 2 note that put it on
  `Loaded`. A change that early is still placed after `Loaded`, because the settle timer waits a
  second and runs at a lower priority.
- No automated test was added: the test project references Core only and cannot open a window. The
  failing case was the three crashes; the passing one is two launches of the fixed build, with no
  crash logged since.
- After the fix: `dotnet clean`, `dotnet build` with 0 warnings and 0 errors, 1786 tests pass.
- All five checks passed on the fixed build. Disconnecting the portrait monitor moved the HUD to the
  main monitor in one move with the placement line in the panel, and reconnecting it put the HUD
  back and cleared the line. The settings file was byte-identical before and after. A drag on the
  main monitor while it was disconnected was saved, and held after reconnecting and after a relaunch.

## Checkpoints

### CP: Phase 1 Core placement — 2026-11-11
tests: 1786 pass / 0 fail / 0 skip
build: pass, 0 warnings (`dotnet clean`, `dotnet build`, `dotnet test --no-build`)
done: 1.1, 1.2, 1.3, 1.4
criteria_met: AC-2, AC-3, AC-4, AC-7 in Core; AC-1, AC-5 and AC-6 in Core, with their shell wiring left to 2.2
notes:
- Run inline and in sequence, as the task list says; each task builds on the one before.
- Every task's tests were run against a stub throwing `NotImplementedException` first, so each failed on behaviour rather than on compilation: 7, 15, 10 and 7 failures.
- 1.2's test for the reported desk with the portrait monitor connected first expected the HUD snapped flush to x -329. The code was right and the test wrong: at the HUD's current width the saved spot leaves its right edge 18 short of the monitor's, outside the snap distance of 16, so today's startup rules leave it at -347. The test was corrected to the saved spot.
- 1.3's no-save rule was proven against a deliberate mutation: `HudMemory.Place` calling the save failed both no-save tests, and was reverted.
- 1.4's argument went on `PanelReadout.ComposeAll`, where `settingsNotice` already is, not on `Compose` as the plan first said; plan and task text corrected.
- `HudPlacement.Inset` now exists in Core beside the window's own copy; 2.2 removes the window's.
issues: none

### CP: Phase 2 Shell — 2026-11-11
tests: 1786 pass / 0 fail / 0 skip
build: pass, 0 warnings (`dotnet clean`, `dotnet build`, `dotnet test --no-build`)
done: 2.1, 2.2, 2.3
criteria_met: AC-1 to AC-8 in code; AC-1, AC-2 and AC-6 on a real desk wait on the Build Verification checks by hand
notes:
- 2.1 and 2.2 test-first suspended as planned; `InteropSeamTests` still pass, so every Win32 call stays in `NativeMethods`.
- The window's own `Inset`, `Screens`, `WorkAreaUnderHud` and the native `WorkAreaAtCornerOf` and `MonitorFromPoint` were removed; the `deferred:` note on per-monitor DPI moved to `HudWindow.Monitors`.
- The change hook is attached on `Loaded`, after the first placement, so a change before then cannot place a HUD that has no size yet.
- `AwayFromSaved` is set by each placement and cleared by a drop, as AC-6 says, rather than recomputed from the drop: a drop is where the user left the HUD by definition.
issues: none

### CP: Final — 2027-01-01
tests: 1791 pass / 0 fail / 0 skip
build: pass, 0 warnings (`dotnet clean`, `dotnet build`, `dotnet test --no-build`)
startup: `scripts/check-startup.ps1` passes, and fails on all three copies of 2fee068, the version in issue #1
done: Build Verification; review findings resolved or deferred in `tasks.md`
criteria_met: AC-1 to AC-8. AC-1, AC-2, AC-4 and AC-6 also checked by hand on the three-monitor desk
notes:
- Left for the 0.6.1 release: install it, restart, and see that the HUD comes up at its saved spot after sign-in.
- Issue #3's fix is covered by tests and was not checked on screen; issue #4's was checked with the HUD at the portrait monitor's left edge.
issues: none open
