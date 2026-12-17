using OnScreenKeyboard.Core.Heatmap;

namespace OnScreenKeyboard.Core.Tests;

public class TouchHeatmapTests
{
    private readonly TouchHeatmap _map = new();
    private double _seconds;

    [Fact]
    public void Touches_are_counted_where_they_fall()
    {
        _map.RecordKey("KeyA", 1, 0.0, 0.0, true, default);
        _map.RecordKey("KeyA", 1, 0.99, 0.99, true, default);
        _map.RecordKey("KeyA", 1, 1.2, 0.5, true, default);

        KeyTouches key = _map.Keys["KeyA"];
        Assert.Equal(3, key.Count);
        Assert.Equal(8, key.Columns);
        Assert.Equal(1, key.Bins[0]);
        Assert.Equal(1, key.Bins[^1]);
        Assert.Equal(1, key.Bins[(4 * 8) + 7]);
        Assert.Equal((0.0 + 0.99 + 1.2) / 3, key.MeanX, 6);
        Assert.Equal(3, _map.Total);
    }

    [Fact]
    public void A_wide_key_has_more_columns()
    {
        _map.RecordKey("Space", 6.25, 0.5, 0.5, true, default);
        Assert.Equal(50, _map.Keys["Space"].Columns);
    }

    [Fact]
    public void A_key_taken_back_at_once_counts_as_corrected_with_the_key_that_was_meant()
    {
        Type("KeyN", "Backspace", "KeyM");

        Assert.Equal(1, _map.Keys["KeyN"].Corrected);
        Assert.Equal([("KeyN", "KeyM", 1)], _map.MixUps(5));
    }

    [Fact]
    public void Deleting_more_than_one_key_says_nothing_about_which_was_meant()
    {
        Type("KeyA", "KeyN", "Backspace", "Backspace", "KeyM");

        Assert.Equal(1, _map.Keys["KeyN"].Corrected);
        Assert.Equal(0, _map.Keys["KeyA"].Corrected);
        Assert.Empty(_map.MixUps(5));
    }

    [Fact]
    public void A_late_Backspace_is_editing()
    {
        Type("KeyN");
        _seconds += 10;
        Type("Backspace");

        Assert.Equal(0, _map.Keys["KeyN"].Corrected);
    }

    [Fact]
    public void Nothing_is_connected_across_a_pause()
    {
        Type("KeyN");
        _map.Pause();
        Type("Backspace");

        Assert.Equal(0, _map.Keys["KeyN"].Corrected);
    }

    [Fact]
    public void Counts_survive_saving()
    {
        Type("KeyN", "Backspace", "KeyM", "KeyN", "Backspace", "KeyM");
        _map.RecordToolbar(0.5, 0.5);

        TouchHeatmap read = TouchHeatmap.FromJson(_map.ToJson());

        Assert.Equal(_map.ToJson(), read.ToJson());
        Assert.Equal(_map.Total, read.Total);
        Assert.Equal([("KeyN", "KeyM", 2)], read.MixUps(5));
        Assert.Equal(1, read.Toolbar.Sum());
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"keys\":5}")]
    [InlineData("{\"keys\":{\"KeyA\":{\"bins\":[1,2,3]}}}")]
    [InlineData("{\"keys\":{\"KeyA\":{}},\"mixUps\":[{}],\"toolbar\":[1]}")]
    public void A_damaged_file_gives_an_empty_map(string json) => Assert.True(TouchHeatmap.FromJson(json).IsEmpty);

    [Fact]
    public void Clear_forgets_everything()
    {
        Type("KeyN", "Backspace", "KeyM");
        _map.RecordToolbar(0, 0);
        _map.Clear();

        Assert.True(_map.IsEmpty);
        Assert.Empty(_map.MixUps(5));
    }

    private void Type(params string[] keys)
    {
        foreach (string key in keys)
        {
            _map.RecordKey(key, 1, 0.5, 0.5, key.StartsWith("Key", StringComparison.Ordinal), TimeSpan.FromSeconds(_seconds += 0.2));
        }
    }
}
