using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// The layout files of src/OnScreenKeyboard.App/Layouts, which the test project copies next to the
/// test assembly (the originals are never written).
/// </summary>
internal static class ShippedLayouts
{
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Layouts");

    public static KeyboardLayout Load(string id) => LayoutLoader.Load(Path.Combine(Folder, id + ".json"));
}
