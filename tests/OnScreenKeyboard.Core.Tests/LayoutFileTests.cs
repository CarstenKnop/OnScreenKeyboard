using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// <see cref="LayoutLoader.Load"/> and <see cref="LayoutLoader.LoadDirectory"/>, on files written to a
/// folder of their own below the test output folder.
/// </summary>
public sealed class LayoutFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "layout-file-tests", Guid.NewGuid().ToString("N"));

    public LayoutFileTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Load_reads_a_layout_file()
    {
        string path = Write("xx-XX.json", LayoutJson.Minimal().ToJsonString());

        KeyboardLayout layout = LayoutLoader.Load(path);

        Assert.Equal("xx-XX", layout.Id);
        Assert.Equal("KeyA", Assert.Single(layout.Keys).Id);
    }

    [Fact]
    public void Load_names_the_file_in_its_messages()
    {
        string path = Write("broken.json", "{ \"schema\": 2 }");

        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.Load(path));

        Assert.Equal("broken.json: \"schema\" must be 1", exception.Message);
    }

    [Fact]
    public void LoadDirectory_loads_every_json_file_of_the_folder_sorted_by_layout_id()
    {
        Write("a.json", Layout("fr-FR"));
        Write("b.json", Layout("de-DE"));
        Write("c.json", Layout("en-US"));
        Write("readme.txt", "not a layout");
        Directory.CreateDirectory(Path.Combine(_folder, "old"));
        File.WriteAllText(Path.Combine(_folder, "old", "xx-XX.json"), "not even JSON");

        IReadOnlyList<KeyboardLayout> layouts = LayoutLoader.LoadDirectory(_folder);

        Assert.Equal(["de-DE", "en-US", "fr-FR"], layouts.Select(l => l.Id));
    }

    [Fact]
    public void LoadDirectory_names_the_file_that_cannot_be_used()
    {
        Write("de-DE.json", Layout("de-DE"));
        Write("broken.json", "{");

        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.LoadDirectory(_folder));

        Assert.StartsWith("broken.json: not valid JSON (", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadDirectory_of_a_missing_folder_says_which_folder()
    {
        string missing = Path.Combine(_folder, "missing");

        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.LoadDirectory(missing));

        Assert.Equal($"Layout folder not found: {missing}", exception.Message);
    }

    private static string Layout(string id) => LayoutJson.Minimal().With("id", LayoutJson.Quoted(id)).ToJsonString();

    private string Write(string name, string content)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }
}
