# Bingo Privacy Policy

Effective December 30, 2026

This policy covers Bingo, the Windows desktop app published by stevensT at
<https://github.com/stevensT/bingo-hud>. It describes what the released app reads, stores, and
sends.

In short: Bingo has no server and no telemetry, and its developer receives no data from it. It
reads Claude Code and Codex files already on your computer to show your usage. It sends one kind
of network request, to Anthropic, using the sign-in Claude Code already keeps there.

## What Bingo reads

| What | Where | What it is used for |
|---|---|---|
| Claude Code's sign-in file | `.claude\.credentials.json` in your user folder | Bingo takes the OAuth access token and its expiry time, and uses the token to ask Anthropic for your usage. It never changes the file or refreshes the token. |
| Claude Code's transcript files | `.claude\projects` in your user folder | Only the time each file was last changed, to decide how often to check your usage. Bingo does not open these files. |
| Codex's session logs | `sessions` and `archived_sessions` under `.codex` in your user folder, or under the folder `CODEX_HOME` points to | Your Codex usage figures, their reset times, and when Codex recorded them. |

Codex's session logs also contain your conversations. Bingo has to load each log into memory to
find the lines that carry usage figures. It keeps only the usage data from those lines and
discards the rest. It does not save, show, or send your conversations. Bingo does not open
Codex's sign-in file.

Turning a product off with **Show Claude** or **Show Codex** hides it and silences its
notifications. It does not stop Bingo from reading that product's files or, for Claude, from
making the request described below. Quitting Bingo stops both.

## What Bingo sends, and to whom

Bingo makes one kind of network request: a read of your usage from Anthropic, at
`https://api.anthropic.com/api/oauth/usage`, over HTTPS. The request carries:

- your Claude Code access token, which identifies your account to Anthropic;
- standard request headers, including a user agent in Claude Code's format
  (`claude-code/` and a version number).

As with any network request, Anthropic also sees the IP address it comes from. Anthropic returns
your usage percentages, reset times, and related limits. Anthropic's own
[privacy policy](https://www.anthropic.com/legal/privacy) governs how it handles the request.

Bingo makes no network request for Codex, and sends your data to no one else.

## What Bingo stores

Bingo saves two files, both in `%LOCALAPPDATA%\Bingo` on your computer:

- `settings.json`: where the HUD sits on screen, and your display, product, and notification
  threshold choices.
- `alerts.json`: which usage notifications have already been raised, as the product, the usage
  window, the threshold, and the window's reset time. This keeps a notification from repeating.

Neither file contains your access token, your conversations, or your account details. Your token
and usage readings are held in memory while Bingo runs, and are not written to these files or to
any log. Bingo keeps no log file.

Notifications are shown through Windows, which may keep them in its notification center. Windows
may also hold Bingo's program files in your temporary folder, where the app unpacks parts of
itself to run. Those are the app's own components, not your data.

## Telemetry

None. Bingo has no analytics, advertising, tracking, crash reporting, or update check. If Bingo
crashes, Windows may record the crash under your own Windows settings; Bingo's developer receives
nothing from Bingo about it.

## How long data is kept, and how to delete it

- **Settings** stay until you delete them. Uninstalling Bingo leaves them in place, so that
  reinstalling keeps your choices.
- **Notification records** for windows that have since reset are removed the next time Bingo
  starts.
- **The token and usage readings** in memory are gone when Bingo quits.

To delete everything Bingo has saved, quit or uninstall Bingo, then delete the
`%LOCALAPPDATA%\Bingo` folder. In PowerShell:

```
Remove-Item "$env:LOCALAPPDATA\Bingo" -Recurse
```

This does not touch Claude Code's or Codex's files, which belong to those products. Bingo's
developer holds no data about you, so there is nothing to request or delete there.

## Changes and questions

If what Bingo reads, stores, or sends changes, this page will be updated with a new effective
date. Its full history is public in the
[repository](https://github.com/stevensT/bingo-hud/commits/main/PRIVACY.md).

For questions, open an issue at <https://github.com/stevensT/bingo-hud/issues>. Issues are
public, so please do not include tokens or other private details.

Bingo is an independent project and is not affiliated with or endorsed by Anthropic or OpenAI.
