using System.Windows.Automation;
using System.Windows.Threading;

namespace MicMix;

public partial class ExclusionsWindow : Window
{
    private readonly App app;
    private readonly DispatcherTimer timer;
    private string previous = "";
    public ExclusionsWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => timer.Stop();
        timer.Start(); Refresh();
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (ApplicationList == null) return; SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Refresh(); }
    private void ShowAllChanged(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh()
    {
        var excluded = app.Settings.ExcludedApplications.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = app.Engine.Applications?.Applications ?? [];
        var rows = current.Concat(excluded.Where(name => current.All(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).Select(name => new RunningAudioApplication(name, false, 0)))
            .Where(x => (ShowAll.IsChecked == true || x.HasAudio || excluded.Contains(x.Name)) && x.Name.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => excluded.Contains(x.Name)).ThenByDescending(x => x.HasAudio).ThenBy(x => x.Name).ToArray();
        var key = string.Join("|", rows.Select(x => $"{x.Name}:{x.HasAudio}:{x.ProcessCount}:{excluded.Contains(x.Name)}"));
        Summary.Text = Count(excluded.Count);
        if (key == previous && ApplicationList.Children.Count > 0) return;
        previous = key;
        ApplicationList.Children.Clear();
        foreach (var row in rows)
        {
            var content = new DockPanel();
            var detail = new TextBlock { Text = row.ProcessCount == 0 ? "Fermée" : row.HasAudio ? "Audio" : "Sans son", Style = (Style)FindResource("Caption"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            if (row.HasAudio) detail.Foreground = (Brush)FindResource("LiveBrush");
            DockPanel.SetDock(detail, Dock.Right); content.Children.Add(detail);
            content.Children.Add(new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var check = new CheckBox { Content = content, IsChecked = excluded.Contains(row.Name), Tag = row.Name };
            AutomationProperties.SetName(check, "Exclure " + row.Name);
            check.Click += (_, _) =>
            {
                var names = app.Settings.ExcludedApplications.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (check.IsChecked == true) names.Add(row.Name); else names.Remove(row.Name);
                app.Settings.ExcludedApplications = ApplicationRules.NormalizeNames(names);
                app.Engine.Update(app.Settings); app.Save();
                Summary.Text = app.Store.LastError ?? Count(names.Count) + " · enregistré";
                // Keep rows in place until the next refresh so the click cannot land on another app.
            };
            ApplicationList.Children.Add(check);
        }
        if (rows.Length == 0) ApplicationList.Children.Add(new TextBlock { Text = "Aucune application trouvée.\nAffichez aussi les processus sans son pour élargir la liste.", Style = (Style)FindResource("Caption"), Margin = new Thickness(12) });
    }
    private static string Count(int count) => count switch { 0 => "Aucune application exclue", 1 => "1 application exclue", _ => $"{count} applications exclues" };
    private void DoneClick(object sender, RoutedEventArgs e) => Close();
}
