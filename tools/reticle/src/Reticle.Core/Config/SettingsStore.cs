using System.Text.Json;
using Microsoft.Win32;

namespace Reticle.Core.Config;

public interface IStartupRegistrar
{
    bool IsRegistered();

    void SetStartup(bool enabled, string executablePath);
}

public sealed class HkcuStartupRegistrar : IStartupRegistrar
{
    public const string DefaultRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "Reticle";

    private readonly string _subKeyPath;
    private readonly string _valueName;

    public HkcuStartupRegistrar(
        string subKeyPath = DefaultRunSubKeyPath,
        string valueName = DefaultValueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);

        _subKeyPath = subKeyPath;
        _valueName = valueName;
    }

    public bool IsRegistered()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: false);
        return key?.GetValue(_valueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public void SetStartup(bool enabled, string executablePath)
    {
        if (enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
            string fullPath = Path.GetFullPath(executablePath);
            string quotedValue = $"\"{fullPath}\"";
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(_subKeyPath, writable: true);
            key.SetValue(_valueName, quotedValue, RegistryValueKind.String);
            return;
        }

        using RegistryKey? existingKey = Registry.CurrentUser.OpenSubKey(_subKeyPath, writable: true);
        existingKey?.DeleteValue(_valueName, throwOnMissingValue: false);
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _settingsFilePath;
    private readonly IStartupRegistrar? _startupRegistrar;
    private readonly Func<string?> _executablePathProvider;

    public SettingsStore()
        : this(GetDefaultSettingsPath(), new HkcuStartupRegistrar(), () => Environment.ProcessPath)
    {
    }

    public SettingsStore(
        string settingsFilePath,
        IStartupRegistrar? startupRegistrar = null,
        Func<string?>? executablePathProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);

        _settingsFilePath = Path.GetFullPath(settingsFilePath);
        _startupRegistrar = startupRegistrar;
        _executablePathProvider = executablePathProvider ?? (() => Environment.ProcessPath);
    }

    public string SettingsFilePath => _settingsFilePath;

    public static string GetDefaultSettingsPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "Reticle", "settings.json");
    }

    public ReticleSettings Load()
    {
        ReticleSettings settings;

        if (!File.Exists(_settingsFilePath))
        {
            settings = new ReticleSettings();
        }
        else
        {
            try
            {
                string json = File.ReadAllText(_settingsFilePath);
                settings = JsonSerializer.Deserialize<ReticleSettings>(json, SerializerOptions)
                    ?? new ReticleSettings();
            }
            catch
            {
                settings = new ReticleSettings();
            }
        }

        settings.Normalize();

        if (_startupRegistrar is not null)
        {
            settings.RunAtStartup = _startupRegistrar.IsRegistered();
        }

        return settings;
    }

    public void Save(ReticleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        ReticleSettings normalized = settings.Clone().Normalize();
        string? directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempFilePath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(normalized, SerializerOptions);
        File.WriteAllText(tempFilePath, json);
        File.Move(tempFilePath, _settingsFilePath, overwrite: true);

        if (_startupRegistrar is not null)
        {
            string? executablePath = _executablePathProvider();
            if (normalized.RunAtStartup)
            {
                if (!string.IsNullOrWhiteSpace(executablePath))
                {
                    _startupRegistrar.SetStartup(enabled: true, executablePath);
                }
            }
            else
            {
                _startupRegistrar.SetStartup(enabled: false, executablePath ?? string.Empty);
            }
        }
    }
}
