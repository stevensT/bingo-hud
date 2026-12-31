using System.Net.Http;
using System.Reflection;
using System.Windows;
using BingoHud.Core;
using BingoHud.Core.Alerts;
using BingoHud.Core.Codex;
using BingoHud.Core.Credentials;
using BingoHud.Core.Display;
using BingoHud.Core.Monitoring;
using BingoHud.Core.Polling;
using BingoHud.Core.Settings;
using BingoHud.Core.Time;
using BingoHud.Core.Usage;

namespace BingoHud.App;

/// <summary>
/// The composition root. Everything in Core that touches I/O or holds a reading is constructed
/// here and handed to the shell; a pure policy like <see cref="DwellPolicy"/> may be newed
/// where it is used.
/// </summary>
public partial class App : Application
{
    private readonly SystemClock _clock = new();
    private readonly HttpClient _http = new();
    private readonly SettingsStore _settingsStore = new(SettingsStore.DefaultPath);
    private readonly CancellationTokenSource _shutdown = new();

    private UserSettings _settings = UserSettings.Default;
    private QuotaMonitor? _monitor;
    private HudWindow? _hud;
    private DetailPanelWindow? _panel;
    private DateTimeOffset? _panelOpenedAt;
    private TrayIcon? _tray;
    private RefreshResult? _lastRefresh;
    private string? _settingsNotice;
    private ProductSwitches? _productsStandIn;
    private TranscriptActivity? _transcripts;
    private AlertEngine? _alerts;
    private readonly AlertDelivery _delivery;
    private CodexMonitor? _codex;
    private Timer? _codexWatch;

    // Set here rather than beside its declaration: a field initializer cannot use another
    // instance field, and the delivery needs the clock.
    public App()
    {
        _delivery = new AlertDelivery(_clock);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _settings = _settingsStore.Load();

        // Asked once, before the HUD appears, on a new install and on the first start after an
        // upgrade from a version that never asked (codex-quota AC-8a).
        if (_settings.Products is null)
        {
            AskWhichProducts();
        }

        (string? CredentialPath, Uri? Endpoint) overrides;

        try
        {
            overrides = Overrides();
        }
        catch (InvalidOperationException refused)
        {
            // Debug builds only. A windowed app that throws here dies with nothing on screen, so
            // Core's reason is shown before exiting rather than left to vanish.
            MessageBox.Show(refused.Message, "Bingo");
            Shutdown(1);
            return;
        }

        // The data path from the plan: credential file, usage endpoint, monitor, and the loop
        // that drives it. The monitor is the only stateful orchestrator; the alert store
        // remembers what has fired but decides nothing. The shell is not told when a reading
        // changes; it re-reads the monitor once a second, which also keeps the reset countdown
        // moving without a second mechanism.
        _monitor = new QuotaMonitor(
            new FileCredentialProvider(overrides.CredentialPath ?? FileCredentialProvider.DefaultPath),
            new UsageClient(_http, _clock, overrides.Endpoint),
            _clock);

        // Codex is read from its own logs on this machine (codex-quota AC-1). Looked at once now
        // for the first HUD frame, its alerts taken once the tray exists, then looked at every
        // minute off the UI thread and on "Refresh now". Each scan checks every log: a live
        // writer can append records without advancing its file timestamp.
        _codex = new CodexMonitor(
            new CodexLogReader(CodexLogReader.RootFor(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetEnvironmentVariable(CodexLogReader.HomeVariable))),
            _clock);
        _codex.Rescan();

        _transcripts = new TranscriptActivity(TranscriptActivity.DefaultPath, _clock);
        _alerts = new AlertEngine(new AlertStateStore(AlertStateStore.DefaultPath, _clock));

        var loop = new PollLoop(
            _monitor,
            _clock,
            gatherSignals: GatherSignals,
            _alerts,
            thresholds: () => _settings.Thresholds,
            onAlerts: Announce);

        // The HUD is the main window from here, so closing it quits Bingo again, as it always
        // has. The first-start question, when it was asked, had switched this off; see there.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        // A drop is written down the moment it lands (AC-22); placing the HUD never is.
        _hud = new HudWindow(
            new HudMemory(_settings.Position, position => Remember(_settings with { Position = position })),
            _clock,
            HudReadout,
            OpenPanel);
        MainWindow = _hud;
        MainWindow.Show();

        // The tray is the only route to the collapse and direction settings, and the only way to
        // quit: the HUD is frameless and has no close button by design (AC-19).
        _tray = new TrayIcon(
            settings: () => _settings,
            change: Remember,
            openPanel: OpenPanel,
            mute: Mute,
            canMute: () => MuteTargets().Count > 0,
            notificationEnded: () => ShowAlerts(_delivery.Closed()),
            quit: Shutdown);

        AnnounceCodex();
        _codexWatch = new Timer(_ => RescanCodex(), null, CodexRescanInterval, CodexRescanInterval);

        // Started last, once there is somewhere for an alert to go. The first poll happens
        // immediately, and an account already past a threshold would raise an alert from it; a
        // notification dropped because the tray did not exist yet would be lost for good, since
        // the engine records each crossing as fired whether or not anyone showed it.
        //
        // Runs until shutdown, or until the endpoint says this account cannot use it; the loop
        // completes normally in both cases, so there is nothing to await. Anything else that
        // ends it is a bug, and a bug that stopped polling silently would leave the last number
        // on screen looking alive. So it is thrown on the UI thread instead, where it ends the
        // process with the cause attached.
        loop.RunAsync(_shutdown.Token).ContinueWith(
            stopped => Dispatcher.InvokeAsync(() => throw new InvalidOperationException(
                "The poll loop stopped unexpectedly.", stopped.Exception)),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // A fetch in flight is abandoned rather than awaited. Nobody will see its reading.
        _shutdown.Cancel();
        _codexWatch?.Dispose();
        _tray?.Dispose();
        _http.Dispose();
        base.OnExit(e);
    }

    // Debug builds only: point the app at another credential file and another endpoint, so the
    // error states can be forced and seen on screen without touching the real token. Absent from
    // Release, where they would let anything that can set a user's environment redirect the
    // request that carries the token. A fence test holds every environment read to this branch,
    // and DebugOverrides decides what the values are allowed to do.
#if DEBUG
    private static (string? CredentialPath, Uri? Endpoint) Overrides() => DebugOverrides.Resolve(
        Environment.GetEnvironmentVariable(DebugOverrides.CredentialsVariable),
        Environment.GetEnvironmentVariable(DebugOverrides.EndpointVariable));
#else
    private static (string? CredentialPath, Uri? Endpoint) Overrides() => (null, null);
#endif

    /// <summary>
    /// Asks which products to show, and remembers the answer (codex-quota AC-8a, AC-8b).
    ///
    /// <para>
    /// The app quits when its main window closes, and WPF makes the first window created the main
    /// window, which here is this question. Shutdown is made explicit while it is up, so closing
    /// it does not end Bingo before the HUD exists; startup restores the usual mode once the HUD
    /// is the main window.
    /// </para>
    /// <para>
    /// A failed save still leaves the answer in force for this session, and the question comes
    /// back at the next start. Closing the window without answering does the same with what was
    /// found, so the user is never left with a HUD they did not choose for longer than a session.
    /// </para>
    /// </summary>
    private void AskWhichProducts()
    {
        var found = ProductDetection.Detect(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetEnvironmentVariable(CodexLogReader.HomeVariable));

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var question = new FirstStartWindow(FirstStartContent.For(found));
        question.ShowDialog();

        if (question.Answer is { } answer)
        {
            Remember(_settings with { Products = answer });
        }
        else
        {
            _productsStandIn = FirstStartContent.WhenClosed(found);
            _settings = _settings with { Products = _productsStandIn };
        }
    }

    /// <summary>
    /// What the machine and the user are doing, read immediately before each poll.
    /// </summary>
    private PollSignals GatherSignals() => new(
        // deferred: battery state needs a Win32 call, so one row of the cadence table still
        // cannot be reached in the running app. Needs a task.
        PowerConstrained: false,
        SinceUserOpenedPanel: _panelOpenedAt is { } opened ? _clock.Now - opened : null,
        SinceLocalTranscriptActivity: _transcripts?.SinceLastWrite());

    /// <summary>
    /// Opens the detail panel, or brings the open one forward (AC-23).
    ///
    /// <para>
    /// One panel, reused. A second window would be a second copy of the same facts, and closing
    /// one of them would leave the other looking authoritative.
    /// </para>
    /// <para>
    /// Opening it is also a cadence signal: someone looking at the numbers is someone who wants
    /// them current, and the poll loop is told so it can tighten the interval. The signal is the
    /// time since the panel was last opened, so it decays on its own without anything having to
    /// clear it.
    /// </para>
    /// </summary>
    private void OpenPanel()
    {
        _panelOpenedAt = _clock.Now;

        if (_panel is not null)
        {
            _panel.Activate();
            return;
        }

        _panel = new DetailPanelWindow(CurrentPanelContent, RefreshNowAsync) { Owner = MainWindow };
        _panel.Closed += (_, _) => _panel = null;
        _panel.Show();
    }

    /// <summary>
    /// The panel's contents as of this instant. Unlike the HUD, this shows a stale or frozen
    /// reading rather than hiding it, because the panel is where the user asks why.
    /// </summary>
    private PanelContent CurrentPanelContent()
    {
        var state = _monitor?.Current
            ?? new ReadingState(null, Freshness.Fresh, null, TimeSpan.Zero, "not started");
        var codex = _codex?.Current
            ?? new CodexState(CodexPresence.NotLookedYet, null, null, TimeSpan.Zero, null, []);

        return PanelReadout.ComposeAll(
            state, codex, _settings, Version, _clock.Now, culture: null, _lastRefresh, TimeZoneInfo.Local,
            settingsNotice: _settingsNotice,
            placementNotice: PlacementNotice.Describe(away: _hud?.AwayFromSaved == true));
    }

    /// <summary>
    /// Asks for a reading now, at the user's request (AC-28).
    ///
    /// <para>
    /// Held to the same floor as an automatic poll, and refused when it has not elapsed. The
    /// outcome is kept so the panel can say what happened; a refusal that vanished would leave a
    /// button that appears to do nothing.
    /// </para>
    /// <para>
    /// The signals are gathered fresh, exactly as the loop does before its own poll, so the
    /// cadence scheduled after this refresh reflects the machine as it is now.
    /// </para>
    /// </summary>
    private async Task RefreshNowAsync()
    {
        await Task.Run(RescanCodex, _shutdown.Token);

        if (_monitor is null)
        {
            return;
        }

        _lastRefresh = await _monitor.RefreshAsync(GatherSignals(), _shutdown.Token);
    }

    /// <summary>
    /// The running build (AC-24). Read from the assembly rather than written down, so it cannot
    /// disagree with what was actually shipped; Core decides how it reads.
    /// </summary>
    private static string Version => VersionLabel.Describe(
        typeof(App).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// What the HUD shows as of this instant. Core decides all of it: which products get a
    /// section, which windows get a line, how a reading that is no longer current is marked, and
    /// what stands in for the lines when there are none.
    /// </summary>
    private Hud HudReadout()
    {
        // Unreachable as startup is ordered: both monitors are built before the window that asks.
        // It throws rather than substituting a phrase, because the fields are never reassigned —
        // a null here means nothing is reading and never will, and "No reading yet" would sit on
        // screen forever looking like the ordinary first second of a run.
        if (_monitor is null || _codex is null)
        {
            throw new InvalidOperationException(
                "The HUD asked for a reading before startup wired the monitors.");
        }

        return Readout.Compose(_monitor.Current, _codex.Current, _settings, _clock.Now, culture: null, TimeZoneInfo.Local);
    }

    /// <summary>
    /// How often Codex scans are requested. File times cannot safely skip a scan.
    /// </summary>
    private static readonly TimeSpan CodexRescanInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Looks for a Codex turn and announces its alerts. The timer and manual refresh use it.
    /// </summary>
    private void RescanCodex()
    {
        _codex?.Rescan();
        AnnounceCodex();
    }

    /// <summary>
    /// Hands the current Codex reading's new alerts to the same notification path as Claude's.
    /// Startup calls this only once the tray exists, so no alert is recorded without a way to
    /// announce it.
    /// </summary>
    private void AnnounceCodex()
    {
        if (_codex is null || _alerts is null)
        {
            return;
        }

        Announce(CodexAlerts.TakeNew(_alerts, _codex.Current, _settings.Thresholds, _clock.Now));
    }

    /// <summary>
    /// Queues due alerts for desktop notification, grouping waiting crossings into one message (AC-14).
    ///
    /// <para>
    /// The loop runs off the UI thread, and the notification area may only be touched from the
    /// thread that owns it, so this hops back. Core has already decided that these are due and
    /// that each is due only once (AC-15); nothing here re-decides anything.
    /// </para>
    /// </summary>
    private void Announce(IReadOnlyList<Alert> due)
    {
        Dispatcher.InvokeAsync(() => ShowAlerts(_delivery.Add(due)));
    }

    private void ShowAlerts(IReadOnlyList<Alert> due)
    {
        // Filtered here, at the last step, so a product switched off while its alert waited for
        // the visible notification is not announced either.
        var shown = ProductAlerts.Shown(due, _settings.Shown);

        if (AlertMessage.Describe(shown, _settings.Direction, _clock.Now, culture: null, TimeZoneInfo.Local)
            is not { } message)
        {
            return;
        }

        _tray?.Notify(
            message.Title,
            message.Body,
            critical: shown.Any(a => a.Severity == Severity.Critical));
    }

    /// <summary>
    /// Silences every window's current occurrence (AC-18).
    ///
    /// <para>
    /// "The current window" is read as every window on the reading rather than one of them. The
    /// user reaching for mute is saying "not now" about the interruption, not about one of two
    /// quotas they were not asked to choose between. Per-model caps never alert, so the engine
    /// passes over them here.
    /// </para>
    /// <para>
    /// This cannot silence Bingo indefinitely, and that is the point: muting records the
    /// thresholds as already fired for this occurrence only, so it lifts at the next reset with
    /// no mechanism of its own to get wrong.
    /// </para>
    /// </summary>
    private bool Mute()
    {
        if (_alerts is null)
        {
            return false;
        }

        var targets = MuteTargets();

        foreach (var (product, snapshot) in targets)
        {
            foreach (var window in snapshot.Windows)
            {
                _alerts.Mute(window, _settings.Thresholds, product);
            }
        }

        _delivery.Clear();
        return targets.Count > 0;
    }

    /// <summary>The readings Mute acts on: shown products only (codex-quota spec, Decided).</summary>
    private IReadOnlyList<(Product Product, QuotaSnapshot Snapshot)> MuteTargets() =>
        ProductAlerts.Mutable(_settings.Shown, _monitor?.Current.Last, _codex?.Current.Last);

    /// <summary>
    /// Applies a settings change and writes it down (AC-22). The HUD and panel both re-read
    /// once a second, so a change made from the tray shows up without anything being told.
    /// </summary>
    private void Remember(UserSettings changed)
    {
        _settings = changed;
        _settingsNotice = SettingsNotice.Describe(
            _settingsStore.Save(FirstStartContent.ToSave(changed, _productsStandIn)), SettingsStore.DefaultPath);
    }
}
