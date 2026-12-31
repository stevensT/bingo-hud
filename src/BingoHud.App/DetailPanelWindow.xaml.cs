using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BingoHud.Core.Display;

namespace BingoHud.App;

/// <summary>
/// The detail panel (AC-23, AC-24): the two windows with exact reset times, per-model weekly
/// caps, the age of the reading, when the last poll succeeded, why the next one is due when it
/// is, and the running version.
///
/// <para>
/// This is where the HUD is held to account. The HUD marks a reading that is no longer current
/// but has room for little more than that; the panel is where the state gets its sentence, so
/// that "what do I do about this" has an answer somewhere in the app.
/// </para>
/// <para>
/// Every word here is composed in Core. This file places strings and composes none.
/// </para>
/// </summary>
public partial class DetailPanelWindow : Window
{
    private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));

    private readonly Func<PanelContent> _content;
    private readonly Func<Task> _refresh;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private PanelContent? _shown;

    /// <param name="content">Everything the panel shows, composed in Core.</param>
    /// <param name="refresh">
    /// Asks for a refresh now (AC-28). Whether one happened is not returned: the answer shows up
    /// in the next composed content, either as a newer reading or as a refusal that says why.
    /// </param>
    public DetailPanelWindow(Func<PanelContent> content, Func<Task> refresh)
    {
        InitializeComponent();
        _content = content;
        _refresh = refresh;

        Refresh.Click += async (_, _) =>
        {
            // Disabled only for the duration of the call. The monitor joins concurrent callers
            // rather than starting a second fetch, so a double click is harmless; this is for
            // the user, who otherwise gets no sign the button did anything.
            Refresh.IsEnabled = false;

            try
            {
                await _refresh();
            }
            finally
            {
                Refresh.IsEnabled = true;
            }

            Render();
        };

        // Once a second, matching the HUD. The age and the last-poll time are the whole point of
        // this window, and a panel left open showing an age that stopped counting would be
        // saying something false about how old the reading is.
        Render();
        _watch.Tick += (_, _) => Render();
        Loaded += (_, _) => _watch.Start();
        Closed += (_, _) => _watch.Stop();

        // The frame is Windows' to draw, and it draws it light unless asked. Asked here rather
        // than in XAML because there is no XAML for it.
        SourceInitialized += (_, _) =>
            NativeMethods.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    private void Render()
    {
        var content = _content();

        // Most of the panel changes by the minute while it re-reads by the second, so a redraw is
        // skipped when nothing differs.
        if (_shown is not null && _shown.SameAs(content))
        {
            return;
        }

        // A product switched off has no block (codex-quota AC-8). Claude's part is composed
        // either way, so its block is simply hidden.
        ClaudeBlock.Visibility = content.ShowClaude ? Visibility.Visible : Visibility.Collapsed;

        // The advice is the half AC-11 turns on, and this is the only surface with room for it.
        ShowStatus(StatusArea, StatusHeadline, StatusAdvice, content.Status);

        Fill(Windows, content.Windows);
        Fill(PerModelCaps, content.PerModelCaps);

        ShowOrHide(WindowsEmptyState, content.WindowsEmptyState);
        ShowOrHide(PerModelCapsEmptyState, content.PerModelCapsEmptyState);
        ShowOrHide(RefreshNotice, content.RefreshNotice);
        ShowOrHide(SettingsNotice, content.SettingsNotice);
        ShowOrHide(PlacementNotice, content.PlacementNotice);

        Facts.Children.Clear();
        Facts.RowDefinitions.Clear();

        // The age comes first because it qualifies everything above it. Null only before the
        // first reading, when there is no age to give and the rows above are empty anyway.
        if (content.Age is { } age)
        {
            Fact(Facts, "Reading", age);
        }

        Fact(Facts, "Last poll", content.LastPoll);
        Fact(Facts, "Next poll", content.NextPoll);

        DrawCodex(content.Codex, dividerAbove: content.ShowClaude);

        AppFacts.Children.Clear();
        AppFacts.RowDefinitions.Clear();
        Fact(AppFacts, "Version", content.Version);

        // Recorded only once drawn. Recorded first, a draw that failed partway would leave the
        // next tick believing it was already on screen, and it would never be drawn again.
        _shown = content;
    }

    private void Fill(Grid grid, IReadOnlyList<PanelRow> rows)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();

        for (var row = 0; row < rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            Place(grid, new TextBlock { Text = rows[row].Label, Foreground = Dim }, row, column: 0);
            Place(grid, new TextBlock { Text = rows[row].Percent, Margin = new Thickness(12, 0, 0, 0) }, row, column: 1);
            Place(grid, new TextBlock { Text = rows[row].Reset, Foreground = Dim, Margin = new Thickness(12, 0, 0, 0) }, row, column: 2);
        }
    }

    /// <summary>
    /// The Codex block (codex-quota AC-1, AC-6), or nothing when Codex is switched off. Every
    /// word is <see cref="PanelReadout.ComposeCodex"/>'s.
    /// </summary>
    private void DrawCodex(CodexPanel? codex, bool dividerAbove)
    {
        CodexBlock.Visibility = codex is null ? Visibility.Collapsed : Visibility.Visible;

        if (codex is null)
        {
            return;
        }

        CodexDivider.Visibility = dividerAbove ? Visibility.Visible : Visibility.Collapsed;

        ShowStatus(CodexStatusArea, CodexStatusHeadline, CodexStatusAdvice, codex.Status);
        Fill(CodexWindows, codex.Windows);
        ShowOrHide(CodexWindowsEmptyState, codex.WindowsEmptyState);

        CodexFacts.Children.Clear();
        CodexFacts.RowDefinitions.Clear();

        if (codex.Age is { } age)
        {
            Fact(CodexFacts, "Reading", age);
        }

        Fact(CodexFacts, "Last turn", codex.LastTurn);

        // Shown only when present. Never seen filled, so it is shown exactly as Codex wrote it.
        if (codex.ReachedType is { } reached)
        {
            Fact(CodexFacts, "Limit reached", reached);
        }

        if (codex.IgnoredWindows.Count > 0)
        {
            Fact(CodexFacts, "Not shown", string.Join(", ", codex.IgnoredWindows));
        }

        CodexSource.Text = codex.Source;
    }

    private static void ShowStatus(Border area, TextBlock headline, TextBlock advice, StatusMessage? status)
    {
        area.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;

        if (status is not null)
        {
            headline.Text = status.Headline;
            advice.Text = status.Advice;
        }
    }

    private static void ShowOrHide(TextBlock text, string? value)
    {
        text.Text = value ?? string.Empty;
        text.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Fact(Grid facts, string label, string value)
    {
        var row = facts.RowDefinitions.Count;
        facts.RowDefinitions.Add(new RowDefinition());
        Place(facts, new TextBlock { Text = label, Foreground = Dim }, row, column: 0);
        Place(facts, new TextBlock { Text = value, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap }, row, column: 1);
    }

    private static void Place(Grid grid, TextBlock text, int row, int column)
    {
        Grid.SetRow(text, row);
        Grid.SetColumn(text, column);
        grid.Children.Add(text);
    }
}
