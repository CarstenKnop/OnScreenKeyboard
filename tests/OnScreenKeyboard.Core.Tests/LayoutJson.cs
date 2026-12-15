using System.Text.Json.Nodes;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>Layout JSON for the loader tests, built as a tree so that a test can change one field.</summary>
internal static class LayoutJson
{
    /// <summary>The source name the tests give <see cref="LayoutLoader.Parse"/>; every message must start with it.</summary>
    public const string Source = "test-layout.json";

    /// <summary>A valid layout with one text key, <c>KeyA</c>.</summary>
    public static JsonObject Minimal() => WithKeys(TextKey());

    /// <summary>A valid layout with the given keys.</summary>
    public static JsonObject WithKeys(params JsonObject[] keys) => new()
    {
        ["schema"] = 1,
        ["id"] = "xx-XX",
        ["klid"] = "00000409",
        ["keys"] = new JsonArray(keys),
    };

    public static JsonObject TextKey(string id = "KeyA") => new()
    {
        ["id"] = id,
        ["scan"] = "0x1E",
        ["row"] = 2,
        ["x"] = 1.75,
        ["type"] = "char",
        ["label"] = "a",
        ["shift"] = "A",
    };

    public static JsonObject ModifierKey() => new()
    {
        ["id"] = "ShiftLeft",
        ["scan"] = "0x2A",
        ["row"] = 3,
        ["x"] = 0,
        ["w"] = 1.25,
        ["type"] = "modifier",
        ["modifier"] = "shift",
        ["label"] = "Shift",
    };

    public static JsonObject ToggleKey() => new()
    {
        ["id"] = "CapsLock",
        ["scan"] = "0x3A",
        ["row"] = 2,
        ["x"] = 0,
        ["w"] = 1.75,
        ["type"] = "toggle",
        ["toggle"] = "caps",
        ["label"] = "Caps Lock",
    };

    /// <summary>Sets a field to the given JSON text, or removes it when <paramref name="json"/> is null.</summary>
    public static JsonObject With(this JsonObject node, string name, string? json)
    {
        if (json is null)
        {
            node.Remove(name);
        }
        else
        {
            node[name] = JsonNode.Parse(json);
        }

        return node;
    }

    /// <summary>A JSON string literal, or null for null.</summary>
    public static string? Quoted(string? text) => text is null ? null : $"\"{text}\"";

    public static KeyboardLayout Parse(JsonNode root) => LayoutLoader.Parse(root.ToJsonString(), Source);

    /// <summary>Asserts that the layout is rejected with a <see cref="LayoutFormatException"/> and returns it.</summary>
    public static LayoutFormatException Rejects(JsonNode root)
    {
        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => Parse(root));
        Assert.StartsWith(Source + ": ", exception.Message, StringComparison.Ordinal);
        return exception;
    }
}
