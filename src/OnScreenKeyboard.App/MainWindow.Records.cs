using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.App.Views;
using OnScreenKeyboard.Core.Heatmap;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App;

/// <summary>What the keyboard remembers about its user, and only when the settings say so: the words typed and where the keys are hit.</summary>
internal sealed partial class MainWindow
{
    private readonly DispatcherTimer _recordTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private TouchHeatmap _heatmap = new();
    private HeatmapView? _heatmapView;
    private bool _heatmapChanged;
    private bool _wordsChanged;
    private bool _wordsRemembered;

    /// <summary>The focus is in a password field: nothing is recorded, learned or suggested.</summary>
    private bool _passwordField;

    /// <summary>
    /// Set once the text-field watcher runs. Without it the keyboard cannot tell a password field from any other,
    /// and then nothing about what is typed is written to disk.
    /// </summary>
    public bool SeesPasswordFields { get; set; }

    private void InitializeRecords()
    {
        _wordsRemembered = _settings.RememberWords;
        if (_options is { TestMode: true, DataFolder: { } folder })
        {
            UserFiles.Folder = folder;
            _settings.RecordHeatmap = true;
        }

        if (_options.KeepsRecords)
        {
            _heatmap = UserFiles.LoadHeatmap();
        }
        else if (_options.HeatmapPath is { } sample && File.Exists(sample))
        {
            _heatmap = TouchHeatmap.FromJson(File.ReadAllText(sample));
        }

        _keys.Touched += OnKeyTouched;
        _toolbar.PreviewTouchDown += (_, e) => RecordToolbar(e.GetTouchPoint(_toolbar).Position);
        _tracker.Learned += () =>
        {
            _wordsChanged = true;
            StartRecordTimer();
        };
        _recordTimer.Tick += (_, _) => SaveRecords();
    }

    private void UpdateTrackerPrivacy() => _tracker.Private = _passwordField || EditorActive;

    /// <summary>The focus moved to a text field, or away from one.</summary>
    /// <param name="isPassword">It is a password field.</param>
    /// <param name="isTerminal">It is a terminal: passwords are typed there like anything else, so no word is learned.</param>
    private void SetFieldKind(bool isPassword, bool isTerminal)
    {
        _passwordField = isPassword;
        _tracker.Learns = !isTerminal;
        _heatmap.Pause();
        UpdateTrackerPrivacy();
    }

    private void OnKeyTouched(KeyDefinition key, double x, double y)
    {
        if (_settings.RecordHeatmap && !_passwordField && (SeesPasswordFields || _options.TestMode))
        {
            _heatmap.RecordKey(key.Id, key.Width, x, y, key.Type == KeyType.Char || key.Id == "Space", Stopwatch.GetElapsedTime(0));
            _heatmapChanged = true;
            StartRecordTimer();
        }
    }

    private void RecordToolbar(Point position)
    {
        if (_settings.RecordHeatmap && _toolbar.ActualWidth > 0)
        {
            _heatmap.RecordToolbar(position.X / _toolbar.ActualWidth, position.Y / _toolbar.ActualHeight);
            _heatmapChanged = true;
            StartRecordTimer();
        }
    }

    private void StartRecordTimer()
    {
        if (!_recordTimer.IsEnabled && _options.KeepsRecords)
        {
            _recordTimer.Start();
        }
    }

    /// <summary>Writes what changed since the last time to the user's files.</summary>
    public void SaveRecords()
    {
        _recordTimer.Stop();
        if (!_options.KeepsRecords)
        {
            return;
        }

        if (_heatmapChanged)
        {
            UserFiles.SaveHeatmap(_heatmap);
            _heatmapChanged = false;
        }

        if (_wordsChanged && (SeesPasswordFields || _options.TestMode) && _settings.RememberWords)
        {
            foreach ((string path, Task<LoadedDictionary?> task) in _dictionaries)
            {
                if (task is { IsCompletedSuccessfully: true, Result: { } dictionary })
                {
                    UserFiles.SaveWords(Path.GetFileNameWithoutExtension(path), dictionary.Engine);
                }
            }

            _wordsChanged = false;
        }
    }

    /// <summary>Applies the setting "Remember my words": switched off, the saved ones go; switched on, the ones learned since the start are saved.</summary>
    private void ApplyRememberWords()
    {
        if (_wordsRemembered == _settings.RememberWords)
        {
            return;
        }

        _wordsRemembered = _settings.RememberWords;
        if (_wordsRemembered)
        {
            _wordsChanged = true;
            StartRecordTimer();
        }
        else if (_options.KeepsRecords)
        {
            UserFiles.DeleteWords();
        }
    }

    /// <summary>The settings page's "Forget my words": on disk and in memory.</summary>
    private void ForgetWords()
    {
        foreach (Task<LoadedDictionary?> task in _dictionaries.Values)
        {
            if (task is { IsCompletedSuccessfully: true, Result: { } dictionary })
            {
                dictionary.Engine.ClearLearned();
            }
        }

        _tracker.ForgetWords();
        _wordsChanged = false;
        if (_options.KeepsRecords)
        {
            UserFiles.DeleteWords();
        }
    }

    private void ClearHeatmap()
    {
        _heatmap.Clear();
        _heatmapChanged = false;
        if (_options.KeepsRecords)
        {
            UserFiles.SaveHeatmap(_heatmap);
        }
    }

    /// <summary>Saves the heatmap as a picture among the user's pictures; returns what to tell the user.</summary>
    private static string SaveHeatmapPicture(FrameworkElement picture)
    {
        try
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(picture);
            var size = new Size(picture.ActualWidth, picture.ActualHeight);
            var drawing = new DrawingVisual();
            using (DrawingContext context = drawing.RenderOpen())
            {
                context.DrawRectangle(new VisualBrush(picture), null, new Rect(size));
            }

            var bitmap = new RenderTargetBitmap(
                Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)),
                dpi.PixelsPerInchX,
                dpi.PixelsPerInchY,
                PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string name = $"Keyboard heatmap {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png";
            using FileStream file = File.Create(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), name));
            encoder.Save(file);
            return $"Saved in your Pictures folder as \"{name}\".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return "The picture could not be saved.";
        }
    }
}
