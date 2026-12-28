using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Mission search drawer
public partial class MainWindow
{
    private void RenderSearchResults(bool ghostText)
    {
        SearchResultsPanel.Children.Clear();
        foreach (var hit in _searchResults)
        {
            var dp = new DockPanel { LastChildFill = true };
            var fieldTxt = new NornText
            {
                Text = hit.Field,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            };
            DockPanel.SetDock(fieldTxt, Dock.Right);
            dp.Children.Add(fieldTxt);

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new NornText
            {
                Text = hit.RankLabel,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Sky400,
                GhostOutline = ghostText,
                Margin = new Thickness(0, 0, 6, 0),
            });
            left.Children.Add(new NornText
            {
                Text = hit.Name,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Medium,
                Foreground = NornPalette.Slate100,
                GhostOutline = ghostText,
                MaxWidth = 220,
            });
            dp.Children.Add(left);

            var row = new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb(30, 255, 255, 255)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Child = dp,
            };
            string missionId = hit.Id;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _searchOpen = false;
                _searchResults.Clear();
                SearchBox.Text = "";
                _ = _client.SelectMissionAsync(missionId);
                RenderAll();
            };
            SearchResultsPanel.Children.Add(row);
        }
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string q = SearchBox.Text.Trim();
        _searchCts?.Cancel();
        if (q.Length < 2)
        {
            _searchResults.Clear();
            RenderSearchResults(_state.Opacity < 0.30 || _activeStyle == "ghost");
            return;
        }
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        try
        {
            await Task.Delay(120, ct);
            var hits = await _client.SearchMissionsAsync(q);
            if (!ct.IsCancellationRequested)
            {
                _searchResults = hits;
                RenderSearchResults(_state.Opacity < 0.30 || _activeStyle == "ghost");
            }
        }
        catch
        {
            // Cancelled or offline
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _searchOpen = false;
            RenderAll();
        }
        else if (e.Key == Key.Enter && _searchResults.Count > 0)
        {
            var first = _searchResults[0];
            _searchOpen = false;
            _searchResults.Clear();
            SearchBox.Text = "";
            _ = _client.SelectMissionAsync(first.Id);
            RenderAll();
        }
    }
}
