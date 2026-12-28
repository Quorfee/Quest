using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Quest.App.Views;

/// <summary>The game menu, shown in a flyout by every front end.</summary>
public sealed partial class GamePanel : UserControl
{
    public GamePanel()
    {
        InitializeComponent();
    }

    private GameViewModel? Model => DataContext as GameViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Opened again: show the saves as they are now.
        var saves = Model?.SavedGames() ?? [];
        SaveList.ItemsSource = saves;
        NoSaves.IsVisible = saves.Count == 0;
        StoryBox.SelectedItem = Model?.CurrentStory;
        WorldBox.Text = string.Empty;
        WorldProblem.IsVisible = false;
        NotesButton.IsVisible = Model?.Notes > 0;
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        int? seed = null;
        if (!string.IsNullOrWhiteSpace(WorldBox.Text))
        {
            if (!int.TryParse(WorldBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                WorldProblem.IsVisible = true;
                WorldBox.Focus();
                return;
            }

            seed = number;
        }

        if (Model is { } model && StoryBox.SelectedItem is StoryChoice story)
        {
            Close();
            await model.NewGame(story.Id, seed);
        }
    }

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model && sender is Control { DataContext: SavedGame saved })
        {
            Close();
            await model.OpenSaved(saved);
        }
    }

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (Model is { Files: { } files } model)
        {
            Close();
            await model.Export(files);
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (Model is { Files: { } files } model)
        {
            Close();
            await model.Import(files);
        }
    }

    private void OnNote(object? sender, RoutedEventArgs e)
    {
        if (Model?.AddNote(NoteBox.Text) == true)
        {
            NoteBox.Text = string.Empty;
            Close();
        }
        else
        {
            NoteBox.Focus();
        }
    }

    private async void OnNotes(object? sender, RoutedEventArgs e)
    {
        if (Model is { Files: { } files } model)
        {
            Close();
            await model.ExportNotes(files);
        }
    }

    private void Close() => this.FindLogicalAncestorOfType<Popup>()?.Close();
}
