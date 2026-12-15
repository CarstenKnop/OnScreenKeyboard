using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace OnScreenKeyboard.Setup;

/// <summary>
/// The few registry values setup reads and writes: the entry in Settings &gt; Apps under HKEY_LOCAL_MACHINE
/// (<see cref="OpenMachine"/>), and under HKEY_CURRENT_USER (<see cref="OpenUser"/>) the "Start with Windows"
/// value and the entry of the copy version 0.1 installed for the user only. In a test run
/// (<see cref="Product.TestRoot"/>) they are kept in text files instead (machine.txt and user.txt), so the
/// registry is never touched.
/// </summary>
internal abstract class SettingsStore
{
    /// <summary>
    /// HKEY_LOCAL_MACHINE, 64-bit view (where Settings &gt; Apps looks for 64-bit programs). Everyone may read
    /// it; only the administrator part writes it.
    /// </summary>
    public static SettingsStore OpenMachine() =>
        Product.TestRoot is { } root ? new FileStore(Path.Combine(root, "machine.txt")) : new RegistryStore(RegistryHive.LocalMachine);

    /// <summary>HKEY_CURRENT_USER. Never in the administrator part, which may run as another account.</summary>
    public static SettingsStore OpenUser()
    {
        Product.ThrowIfAdministratorPart("HKEY_CURRENT_USER");
        return Product.TestRoot is { } root ? new FileStore(Path.Combine(root, "user.txt")) : new RegistryStore(RegistryHive.CurrentUser);
    }

    public abstract string? GetString(string key, string name);

    public abstract byte[]? GetBytes(string key, string name);

    public abstract void SetString(string key, string name, string value);

    public abstract void SetDword(string key, string name, int value);

    public abstract void DeleteValue(string key, string name);

    public abstract void DeleteKey(string key);

    /// <summary>The names of the key's values; empty when the key is not there.</summary>
    public abstract string[] GetValueNames(string key);

    /// <summary>True when the key is not there, or holds neither values nor keys.</summary>
    public abstract bool IsEmpty(string key);

    /// <summary>Writes the changes (only the test store keeps them back until now).</summary>
    public virtual void Save()
    {
    }

    private sealed class RegistryStore(RegistryHive hive) : SettingsStore
    {
        public override string? GetString(string key, string name)
        {
            using RegistryKey root = Open();
            using RegistryKey? k = root.OpenSubKey(key);
            return k?.GetValue(name) as string;
        }

        public override byte[]? GetBytes(string key, string name)
        {
            using RegistryKey root = Open();
            using RegistryKey? k = root.OpenSubKey(key);
            return k?.GetValue(name) as byte[];
        }

        public override void SetString(string key, string name, string value)
        {
            using RegistryKey root = Open();
            using RegistryKey k = root.CreateSubKey(key);
            k.SetValue(name, value, RegistryValueKind.String);
        }

        public override void SetDword(string key, string name, int value)
        {
            using RegistryKey root = Open();
            using RegistryKey k = root.CreateSubKey(key);
            k.SetValue(name, value, RegistryValueKind.DWord);
        }

        public override void DeleteValue(string key, string name)
        {
            using RegistryKey root = Open();
            using RegistryKey? k = root.OpenSubKey(key, writable: true);
            k?.DeleteValue(name, throwOnMissingValue: false);
        }

        public override void DeleteKey(string key)
        {
            using RegistryKey root = Open();
            root.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }

        public override string[] GetValueNames(string key)
        {
            using RegistryKey root = Open();
            using RegistryKey? k = root.OpenSubKey(key);
            return k?.GetValueNames() ?? [];
        }

        public override bool IsEmpty(string key)
        {
            using RegistryKey root = Open();
            using RegistryKey? k = root.OpenSubKey(key);
            return k is null || (k.ValueCount == 0 && k.SubKeyCount == 0);
        }

        // The 64-bit view in any case: setup is a 64-bit program, but a 32-bit one would otherwise land in WOW6432Node.
        private RegistryKey Open() => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
    }

    /// <summary>One line per value: key, name and value separated by tabs. Byte values are stored as "hex:...", numbers as "dword:...".</summary>
    private sealed class FileStore : SettingsStore
    {
        private readonly string _path;
        private readonly Dictionary<string, (string Key, string Name, string Value)> _values = new(StringComparer.OrdinalIgnoreCase);

        public FileStore(string path)
        {
            _path = path;
            if (!File.Exists(path))
            {
                return;
            }

            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length == 3)
                {
                    _values[Id(parts[0], parts[1])] = (parts[0], parts[1], parts[2]);
                }
            }
        }

        public override string? GetString(string key, string name) =>
            _values.TryGetValue(Id(key, name), out var entry) && !entry.Value.StartsWith("hex:", StringComparison.Ordinal) ? entry.Value : null;

        public override byte[]? GetBytes(string key, string name)
        {
            if (!_values.TryGetValue(Id(key, name), out var entry) || !entry.Value.StartsWith("hex:", StringComparison.Ordinal))
            {
                return null;
            }

            string hex = entry.Value.Substring(4);
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            return bytes;
        }

        public override void SetString(string key, string name, string value) => _values[Id(key, name)] = (key, name, value);

        public override void SetDword(string key, string name, int value) =>
            _values[Id(key, name)] = (key, name, "dword:" + value.ToString(CultureInfo.InvariantCulture));

        public override void DeleteValue(string key, string name) => _values.Remove(Id(key, name));

        public override void DeleteKey(string key)
        {
            foreach (string id in _values.Where(v => string.Equals(v.Value.Key, key, StringComparison.OrdinalIgnoreCase)).Select(v => v.Key).ToList())
            {
                _values.Remove(id);
            }
        }

        public override string[] GetValueNames(string key) =>
            _values.Values.Where(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase)).Select(v => v.Name).ToArray();

        // A key is only written down through its values (and the keys below it through theirs).
        public override bool IsEmpty(string key) =>
            !_values.Values.Any(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase) || v.Key.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase));

        public override void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllLines(_path, _values.Values.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Select(v => $"{v.Key}\t{v.Name}\t{v.Value}"), new UTF8Encoding(false));
        }

        private static string Id(string key, string name) => key + "\t" + name;
    }
}
