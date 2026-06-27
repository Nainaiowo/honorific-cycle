using Dalamud.Game.Command;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using HonorificCycle.Windows;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace HonorificCycle;

public sealed class Plugin : IDalamudPlugin
{
    private const string MainCommandName = "/honorificcycle";
    private const string ShortCommandName = "/hcycle";
    private const double CycleCheckIntervalSeconds = 0.25;
    public const int MaxTitleLength = 32;
    public const int MaxCycleTitles = 32;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem windowSystem = new("HonorificCycle");
    private readonly ConfigWindow configWindow;
    private readonly ICallGateSubscriber<int, string, object> setCharacterTitle;
    private readonly ICallGateSubscriber<int, object> clearCharacterTitle;
    private DateTime nextCycleCheckAtUtc = DateTime.MinValue;
    private string? lastSentJson;
    private ulong? lastSentEntityId;
    private string? lastLoggedHonorificFailure;
    private bool disposed;

    private sealed record DisplayTitle(string Title, HonorificTitleStyle? Style, int EntryIndex);

    private sealed record DisplayTitleOption(int EntryIndex, string Title, double DurationSeconds, HonorificTitleStyle? Style);

    public Configuration Configuration { get; }

    public string LastTitle { get; private set; } = string.Empty;

    public string LastError { get; private set; } = string.Empty;

    public string LastSummary { get; private set; } = "No title configured.";

    public int ActiveTitleIndex { get; private set; } = -1;

    public int ConfiguredTitleCount => Configuration.TitleEntries.Count(entry => !string.IsNullOrWhiteSpace(SanitizeTitle(entry.Title)));

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        NormalizeConfiguration();

        setCharacterTitle = PluginInterface.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        clearCharacterTitle = PluginInterface.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");

        configWindow = new ConfigWindow(this)
        {
            IsOpen = false,
        };
        windowSystem.AddWindow(configWindow);

        CommandManager.AddHandler(MainCommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Honorific Cycle.",
        });
        CommandManager.AddHandler(ShortCommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Honorific Cycle.",
        });

        Framework.Update += OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        RefreshTitle(force: true);
    }

    public void Dispose()
    {
        disposed = true;
        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        CommandManager.RemoveHandler(ShortCommandName);
        CommandManager.RemoveHandler(MainCommandName);
        windowSystem.RemoveAllWindows();
    }

    public void ToggleConfigUi()
    {
        configWindow.Toggle();
    }

    public void SetEnabled(bool enabled)
    {
        Configuration.Enabled = enabled;
        Configuration.Save();
        if (!enabled)
        {
            ActiveTitleIndex = -1;
            LastSummary = "Disabled.";
            ClearTitle(force: true);
            return;
        }

        RefreshTitle(force: true);
    }

    public void SetRotateTitles(bool rotate)
    {
        Configuration.RotateTitles = rotate;
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetDefaultTitleDurationSeconds(float seconds)
    {
        Configuration.DefaultTitleDurationSeconds = Math.Clamp(seconds, 2.0f, 120.0f);
        Configuration.Save();
    }

    public void AddTitle()
    {
        if (Configuration.TitleEntries.Count >= MaxCycleTitles)
        {
            return;
        }

        Configuration.TitleEntries.Add(new CycleTitleEntry
        {
            Title = "New title",
            DurationSeconds = Configuration.DefaultTitleDurationSeconds,
            Style = CreateStyleFromCurrentConfiguration(),
        });
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetTitle(int index, string title)
    {
        if (!IsTitleIndexValid(index))
        {
            return;
        }

        Configuration.TitleEntries[index].Title = CleanEditableTitle(title);
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetTitleDuration(int index, float seconds)
    {
        if (!IsTitleIndexValid(index))
        {
            return;
        }

        Configuration.TitleEntries[index].DurationSeconds = Math.Clamp(seconds, 2.0f, 120.0f);
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetTitleUseColor(int index, bool useColor)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.UseColor = useColor;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleColor(int index, Vector3 color)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.Color = color;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleUseGlow(int index, bool useGlow)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.UseGlow = useGlow;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleGlowMode(int index, HonorificGlowMode mode)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.GlowMode = mode;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleGlow(int index, Vector3 glow)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.Glow = glow;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleGradientSecondColor(int index, Vector3 color)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.GradientSecondColor = color;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleGradientColourSet(int index, int preset)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.GradientColourSet = Math.Clamp(preset, 0, Configuration.MaxHonorificGradientPreset);
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void SetTitleGradientAnimationStyle(int index, HonorificGradientAnimationStyle animationStyle)
    {
        if (TryGetTitleStyle(index, out var style))
        {
            style.GradientAnimationStyle = animationStyle;
            Configuration.Save();
            RefreshTitle(force: true);
        }
    }

    public void RemoveTitle(int index)
    {
        if (!IsTitleIndexValid(index))
        {
            return;
        }

        Configuration.TitleEntries.RemoveAt(index);
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetIsPrefix(bool isPrefix)
    {
        Configuration.IsPrefix = isPrefix;
        Configuration.Save();
        RefreshTitle(force: true);
    }

    public void SetUseColor(bool useColor)
    {
        Configuration.UseColor = useColor;
        Configuration.Save();
    }

    public void SetColor(Vector3 color)
    {
        Configuration.Color = color;
        Configuration.Save();
    }

    public void SetUseGlow(bool useGlow)
    {
        Configuration.UseGlow = useGlow;
        Configuration.Save();
    }

    public void SetGlowMode(HonorificGlowMode mode)
    {
        Configuration.GlowMode = mode;
        Configuration.Save();
    }

    public void SetGlow(Vector3 glow)
    {
        Configuration.Glow = glow;
        Configuration.Save();
    }

    public void SetGradientSecondColor(Vector3 color)
    {
        Configuration.GradientSecondColor = color;
        Configuration.Save();
    }

    public void SetGradientColourSet(int preset)
    {
        Configuration.GradientColourSet = Math.Clamp(preset, 0, Configuration.MaxHonorificGradientPreset);
        Configuration.Save();
    }

    public void SetGradientAnimationStyle(HonorificGradientAnimationStyle style)
    {
        Configuration.GradientAnimationStyle = style;
        Configuration.Save();
    }

    public void ApplyNow()
    {
        RefreshTitle(force: true);
    }

    public void ClearTitleFromUi()
    {
        ActiveTitleIndex = -1;
        LastSummary = "Cleared the current Honorific title.";
        ClearTitle(force: true);
    }

    private void NormalizeConfiguration()
    {
        Configuration.DefaultTitleDurationSeconds = Math.Clamp(Configuration.DefaultTitleDurationSeconds, 2.0f, 120.0f);
        Configuration.GradientColourSet = Math.Clamp(Configuration.GradientColourSet, 0, Configuration.MaxHonorificGradientPreset);
        Configuration.TitleEntries ??= [];
        if (Configuration.TitleEntries.Count > MaxCycleTitles)
        {
            Configuration.TitleEntries = Configuration.TitleEntries.Take(MaxCycleTitles).ToList();
        }

        foreach (var entry in Configuration.TitleEntries)
        {
            entry.Title = CleanEditableTitle(entry.Title);
            entry.DurationSeconds = Math.Clamp(entry.DurationSeconds, 2.0f, 120.0f);
            entry.Style ??= CreateStyleFromCurrentConfiguration();
            NormalizeStyle(entry.Style);
        }

        Configuration.Save();
    }

    private bool IsTitleIndexValid(int index)
    {
        return index >= 0 && index < Configuration.TitleEntries.Count;
    }

    private bool TryGetTitleStyle(int index, out HonorificTitleStyle style)
    {
        style = null!;
        if (!IsTitleIndexValid(index))
        {
            return false;
        }

        var entry = Configuration.TitleEntries[index];
        entry.Style ??= CreateStyleFromCurrentConfiguration();
        NormalizeStyle(entry.Style);
        style = entry.Style;
        return true;
    }

    private HonorificTitleStyle CreateStyleFromCurrentConfiguration()
    {
        return new HonorificTitleStyle
        {
            UseColor = Configuration.UseColor,
            Color = Configuration.Color,
            UseGlow = Configuration.UseGlow,
            GlowMode = Configuration.GlowMode,
            Glow = Configuration.Glow,
            GradientSecondColor = Configuration.GradientSecondColor,
            GradientColourSet = Math.Clamp(Configuration.GradientColourSet, 0, Configuration.MaxHonorificGradientPreset),
            GradientAnimationStyle = Configuration.GradientAnimationStyle,
        };
    }

    private static void NormalizeStyle(HonorificTitleStyle style)
    {
        style.GradientColourSet = Math.Clamp(style.GradientColourSet, 0, Configuration.MaxHonorificGradientPreset);
    }

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        if (trimmed.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            ClearTitleFromUi();
            return;
        }

        if (trimmed.Equals("add", StringComparison.OrdinalIgnoreCase))
        {
            AddTitle();
            ToggleConfigUi();
            return;
        }

        if (trimmed.Equals("apply", StringComparison.OrdinalIgnoreCase))
        {
            ApplyNow();
            return;
        }

        ToggleConfigUi();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (disposed)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (now < nextCycleCheckAtUtc)
        {
            return;
        }

        nextCycleCheckAtUtc = now + TimeSpan.FromSeconds(CycleCheckIntervalSeconds);
        RefreshTitle(force: false);
    }

    private void RefreshTitle(bool force)
    {
        if (!Configuration.Enabled)
        {
            ActiveTitleIndex = -1;
            LastSummary = "Disabled.";
            ClearTitle(force: false);
            return;
        }

        var displayTitle = SelectDisplayTitle();
        var title = SanitizeTitle(displayTitle.Title);
        if (string.IsNullOrWhiteSpace(title))
        {
            ActiveTitleIndex = -1;
            LastSummary = "No titles configured.";
            ClearTitle(force);
            return;
        }

        ActiveTitleIndex = displayTitle.EntryIndex;
        LastSummary = Configuration.RotateTitles && ConfiguredTitleCount > 1
            ? $"Cycling {ConfiguredTitleCount} titles."
            : "Showing configured title.";
        SetTitle(title, displayTitle.Style, force);
    }

    private void SetTitle(string title, HonorificTitleStyle? style, bool force)
    {
        var titleJson = BuildHonorificTitleJson(title, style);
        try
        {
            _ = Framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    if (disposed)
                    {
                        return;
                    }

                    if (!TryGetLocalPlayerIpcTarget(out var objectIndex, out var entityId))
                    {
                        LastError = "Waiting for local player before sending Honorific title.";
                        return;
                    }

                    if (!force && entityId == lastSentEntityId && string.Equals(titleJson, lastSentJson, StringComparison.Ordinal))
                    {
                        return;
                    }

                    setCharacterTitle.InvokeAction(objectIndex, titleJson);
                    lastSentJson = titleJson;
                    lastSentEntityId = entityId;
                    lastLoggedHonorificFailure = null;
                    LastTitle = title;
                    LastError = string.Empty;
                }
                catch (Exception ex)
                {
                    HandleHonorificFailure(ex, "Could not send title to Honorific.");
                }
            });
        }
        catch (Exception ex)
        {
            HandleHonorificFailure(ex, "Could not queue Honorific title update.");
        }
    }

    private void ClearTitle(bool force)
    {
        try
        {
            _ = Framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    if (disposed)
                    {
                        return;
                    }

                    if (!TryGetLocalPlayerIpcTarget(out var objectIndex, out _))
                    {
                        LastTitle = string.Empty;
                        lastSentJson = null;
                        lastSentEntityId = null;
                        return;
                    }

                    if (!force && lastSentJson is null)
                    {
                        LastTitle = string.Empty;
                        return;
                    }

                    clearCharacterTitle.InvokeAction(objectIndex);
                    lastLoggedHonorificFailure = null;
                    LastError = string.Empty;
                }
                catch (Exception ex)
                {
                    HandleHonorificFailure(ex, "Could not clear Honorific title.");
                }
                finally
                {
                    lastSentJson = null;
                    lastSentEntityId = null;
                    LastTitle = string.Empty;
                }
            });
        }
        catch (Exception ex)
        {
            HandleHonorificFailure(ex, "Could not queue Honorific title clear.");
        }
    }

    private bool TryGetLocalPlayerIpcTarget(out int objectIndex, out ulong entityId)
    {
        objectIndex = -1;
        entityId = 0;
        try
        {
            var localPlayer = Objects.LocalPlayer;
            if (localPlayer is null)
            {
                return false;
            }

            objectIndex = (int)localPlayer.ObjectIndex;
            entityId = localPlayer.EntityId;
            return objectIndex >= 0;
        }
        catch
        {
            return false;
        }
    }

    private void HandleHonorificFailure(Exception ex, string logMessage)
    {
        LastError = IsHonorificIpcUnavailable(ex)
            ? "Honorific IPC is not available. Make sure Honorific is loaded."
            : $"Honorific IPC failed: {ex.Message}";

        var failureKey = $"{logMessage}|{ex.GetType().FullName}|{ex.Message}";
        if (string.Equals(lastLoggedHonorificFailure, failureKey, StringComparison.Ordinal))
        {
            return;
        }

        lastLoggedHonorificFailure = failureKey;
        Log.Warning(ex, logMessage);
    }

    private static bool IsHonorificIpcUnavailable(Exception ex)
    {
        return ex.GetType().Name.Contains("IpcNotReady", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("was not registered", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("IPC", StringComparison.OrdinalIgnoreCase);
    }

    private string BuildHonorificTitleJson(string title, HonorificTitleStyle? style)
    {
        var payload = new Dictionary<string, object>
        {
            ["Title"] = title,
            ["IsPrefix"] = Configuration.IsPrefix,
        };

        var useColor = style?.UseColor ?? Configuration.UseColor;
        var color = style?.Color ?? Configuration.Color;
        var useGlow = style?.UseGlow ?? Configuration.UseGlow;
        var glowMode = style?.GlowMode ?? Configuration.GlowMode;
        var glow = style?.Glow ?? Configuration.Glow;
        var gradientSecondColor = style?.GradientSecondColor ?? Configuration.GradientSecondColor;
        var gradientColourSet = Math.Clamp(style?.GradientColourSet ?? Configuration.GradientColourSet, 0, Configuration.MaxHonorificGradientPreset);
        var gradientAnimationStyle = style?.GradientAnimationStyle ?? Configuration.GradientAnimationStyle;

        if (useColor)
        {
            payload["Color"] = ToVectorPayload(color);
        }

        if (useGlow)
        {
            switch (glowMode)
            {
                case HonorificGlowMode.PresetGradient:
                    payload["GradientColourSet"] = gradientColourSet;
                    payload["GradientAnimationStyle"] = gradientAnimationStyle.ToString();
                    break;
                case HonorificGlowMode.TwoColorGradient:
                    payload["GradientColourSet"] = -1;
                    payload["GradientAnimationStyle"] = gradientAnimationStyle.ToString();
                    payload["Glow"] = ToVectorPayload(glow);
                    payload["Color3"] = ToVectorPayload(gradientSecondColor);
                    break;
                default:
                    payload["Glow"] = ToVectorPayload(glow);
                    break;
            }
        }

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static object ToVectorPayload(Vector3 vector)
    {
        return new { vector.X, vector.Y, vector.Z };
    }

    private DisplayTitle SelectDisplayTitle()
    {
        var titles = Configuration.TitleEntries
            .Select((entry, index) => new DisplayTitleOption(
                index,
                SanitizeTitle(entry.Title),
                Math.Clamp(entry.DurationSeconds, 2.0f, 120.0f),
                entry.Style))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Title))
            .ToList();

        if (titles.Count == 0)
        {
            return new DisplayTitle(string.Empty, null, -1);
        }

        if (!Configuration.RotateTitles || titles.Count == 1)
        {
            return new DisplayTitle(titles[0].Title, titles[0].Style, titles[0].EntryIndex);
        }

        var cycleSeconds = titles.Sum(entry => entry.DurationSeconds);
        var cursor = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0) % cycleSeconds;
        foreach (var title in titles)
        {
            if (cursor < title.DurationSeconds)
            {
                return new DisplayTitle(title.Title, title.Style, title.EntryIndex);
            }

            cursor -= title.DurationSeconds;
        }

        return new DisplayTitle(titles[0].Title, titles[0].Style, titles[0].EntryIndex);
    }

    private static string SanitizeTitle(string rawTitle)
    {
        var text = new string((rawTitle ?? string.Empty)
            .Where(character => !char.IsControl(character))
            .ToArray()).Trim();
        while (text.Contains("  ", StringComparison.Ordinal))
        {
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        }

        return TruncateForHonorific(text, MaxTitleLength, addEllipsis: true);
    }

    private static string CleanEditableTitle(string rawTitle)
    {
        var text = new string((rawTitle ?? string.Empty)
            .Where(character => !char.IsControl(character))
            .ToArray());
        return TruncateForHonorific(text, MaxTitleLength, addEllipsis: false);
    }

    private static string TruncateForHonorific(string text, int maxChars, bool addEllipsis)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var indexes = StringInfo.ParseCombiningCharacters(text);
        var suffix = addEllipsis ? "..." : string.Empty;
        var maxPrefixChars = Math.Max(0, maxChars - suffix.Length);
        var endIndex = 0;
        foreach (var index in indexes)
        {
            if (index > maxPrefixChars)
            {
                break;
            }

            endIndex = index;
        }

        var nextIndex = indexes.FirstOrDefault(index => index > endIndex);
        if (nextIndex > 0 && nextIndex <= maxPrefixChars)
        {
            endIndex = nextIndex;
        }

        if (endIndex == 0)
        {
            return suffix.Length <= maxChars ? suffix : string.Empty;
        }

        var truncated = text[..endIndex];
        return addEllipsis ? truncated.TrimEnd() + suffix : truncated;
    }
}
