using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using System;
using System.Numerics;

namespace HonorificCycle.Windows;

public sealed class ConfigWindow : Window, IDisposable
{
    private const int TitleInputBufferLength = 256;

    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("Honorific Cycle###HonorificCycleConfig")
    {
        this.plugin = plugin;
        Size = new Vector2(560.0f, 480.0f);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
    }

    public override void Draw()
    {
        var config = plugin.Configuration;

        var enabled = config.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            plugin.SetEnabled(enabled);
        }

        ImGui.SameLine();
        if (ImGui.Button("Apply now"))
        {
            plugin.ApplyNow();
        }

        ImGui.SameLine();
        if (ImGui.Button("Clear title"))
        {
            plugin.ClearTitleFromUi();
        }

        DrawTitleCycleSettings(config);

        var isPrefix = config.IsPrefix;
        if (ImGui.Checkbox("Use as prefix", ref isPrefix))
        {
            plugin.SetIsPrefix(isPrefix);
        }

        ImGui.Separator();
        DrawStyleSettings(config);
        ImGui.Separator();
        DrawStatus();
    }

    private void DrawTitleCycleSettings(Configuration config)
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Title cycle");
        DrawDisabledWrapped("Add titles, set how long each title stays active, and optionally give each one its own Honorific style.");

        var rotate = config.RotateTitles;
        if (ImGui.Checkbox("Rotate titles", ref rotate))
        {
            plugin.SetRotateTitles(rotate);
        }

        var defaultDuration = config.DefaultTitleDurationSeconds;
        if (ImGui.SliderFloat("New title duration", ref defaultDuration, 2.0f, 120.0f, "%.0f sec"))
        {
            plugin.SetDefaultTitleDurationSeconds(defaultDuration);
        }

        if (config.TitleEntries.Count >= Plugin.MaxCycleTitles)
        {
            ImGui.BeginDisabled();
        }

        if (ImGui.Button("Add title"))
        {
            plugin.AddTitle();
        }

        if (config.TitleEntries.Count >= Plugin.MaxCycleTitles)
        {
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled($"Maximum titles reached ({Plugin.MaxCycleTitles}).");
        }

        if (config.TitleEntries.Count == 0)
        {
            ImGui.TextDisabled("No titles configured.");
            return;
        }

        for (var i = 0; i < config.TitleEntries.Count; i++)
        {
            var entry = config.TitleEntries[i];
            var title = entry.Title;
            var activeMarker = plugin.ActiveTitleIndex == i ? " *" : string.Empty;
            ImGui.TextUnformatted($"Title {i + 1}{activeMarker}");
            ImGui.SameLine();
            var removeWidth = ImGui.CalcTextSize("Remove").X + (ImGui.GetStyle().FramePadding.X * 2.0f);
            var countWidth = ImGui.CalcTextSize($"{Plugin.MaxTitleLength}/{Plugin.MaxTitleLength}").X;
            var inputWidth = ImGui.GetContentRegionAvail().X - removeWidth - countWidth - (ImGui.GetStyle().ItemSpacing.X * 2.0f);
            ImGui.SetNextItemWidth(MathF.Max(140.0f, inputWidth));
            if (ImGui.InputText($"##CycleTitle{i}", ref title, TitleInputBufferLength))
            {
                plugin.SetTitle(i, title);
            }

            ImGui.SameLine();
            DrawTitleCharacterCount(title.Length);

            ImGui.SameLine();
            if (ImGui.Button($"Remove##CycleTitle{i}"))
            {
                plugin.RemoveTitle(i);
                break;
            }

            var durationSeconds = entry.DurationSeconds;
            if (ImGui.SliderFloat($"Title {i + 1} duration##CycleTitleDuration{i}", ref durationSeconds, 2.0f, 120.0f, "%.0f sec"))
            {
                plugin.SetTitleDuration(i, durationSeconds);
            }

            var style = entry.Style ?? new HonorificTitleStyle();
            if (ImGui.TreeNode($"Title {i + 1} Honorific style##CycleTitleStyle{i}"))
            {
                DrawDisabledWrapped("This style only applies to this title. Removing the title removes its style.");
                DrawStyleControls(
                    $"CycleTitleStyle{i}",
                    style.UseColor,
                    value => plugin.SetTitleUseColor(i, value),
                    style.Color,
                    value => plugin.SetTitleColor(i, value),
                    style.UseGlow,
                    value => plugin.SetTitleUseGlow(i, value),
                    style.GlowMode,
                    value => plugin.SetTitleGlowMode(i, value),
                    style.Glow,
                    value => plugin.SetTitleGlow(i, value),
                    style.GradientSecondColor,
                    value => plugin.SetTitleGradientSecondColor(i, value),
                    style.GradientColourSet,
                    value => plugin.SetTitleGradientColourSet(i, value),
                    style.GradientAnimationStyle,
                    value => plugin.SetTitleGradientAnimationStyle(i, value));
                ImGui.TreePop();
            }
        }
    }

    private static void DrawTitleCharacterCount(int length)
    {
        var color = length > Plugin.MaxTitleLength
            ? new Vector4(1.0f, 0.25f, 0.25f, 1.0f)
            : length == Plugin.MaxTitleLength
                ? new Vector4(1.0f, 0.75f, 0.2f, 1.0f)
                : new Vector4(0.65f, 0.65f, 0.65f, 1.0f);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted($"{length}/{Plugin.MaxTitleLength}");
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Honorific counts C# string length, so some symbols may count as more than one character.");
        }
    }

    private void DrawStyleSettings(Configuration config)
    {
        ImGui.TextUnformatted("Default Honorific style");
        DrawDisabledWrapped("New titles start with these settings. Existing titles keep their own style until edited.");

        DrawStyleControls(
            "DefaultStyle",
            config.UseColor,
            plugin.SetUseColor,
            config.Color,
            plugin.SetColor,
            config.UseGlow,
            plugin.SetUseGlow,
            config.GlowMode,
            plugin.SetGlowMode,
            config.Glow,
            plugin.SetGlow,
            config.GradientSecondColor,
            plugin.SetGradientSecondColor,
            config.GradientColourSet,
            plugin.SetGradientColourSet,
            config.GradientAnimationStyle,
            plugin.SetGradientAnimationStyle);
    }

    private void DrawStyleControls(
        string id,
        bool useColor,
        Action<bool> setUseColor,
        Vector3 color,
        Action<Vector3> setColor,
        bool useGlow,
        Action<bool> setUseGlow,
        HonorificGlowMode glowMode,
        Action<HonorificGlowMode> setGlowMode,
        Vector3 glow,
        Action<Vector3> setGlow,
        Vector3 gradientSecondColor,
        Action<Vector3> setGradientSecondColor,
        int gradientColourSet,
        Action<int> setGradientColourSet,
        HonorificGradientAnimationStyle gradientAnimationStyle,
        Action<HonorificGradientAnimationStyle> setGradientAnimationStyle)
    {
        if (ImGui.Checkbox($"Use color##{id}UseColor", ref useColor))
        {
            setUseColor(useColor);
        }

        if (ImGui.ColorEdit3($"Color##{id}Color", ref color))
        {
            setColor(color);
        }

        if (ImGui.Checkbox($"Use glow##{id}UseGlow", ref useGlow))
        {
            setUseGlow(useGlow);
        }

        if (ImGui.BeginCombo($"Glow mode##{id}GlowMode", GetGlowModeLabel(glowMode)))
        {
            foreach (var mode in Enum.GetValues<HonorificGlowMode>())
            {
                var selected = mode == glowMode;
                if (ImGui.Selectable(GetGlowModeLabel(mode), selected))
                {
                    setGlowMode(mode);
                }

                if (selected)
                {
                    ImGui.SetItemDefaultFocus();
                }
            }

            ImGui.EndCombo();
        }

        if (glowMode is HonorificGlowMode.PresetGradient or HonorificGlowMode.TwoColorGradient)
        {
            DrawDisabledWrapped("Preset and two-color gradients are Honorific supporter/donator visual options.");
        }

        if (glowMode is HonorificGlowMode.Solid or HonorificGlowMode.TwoColorGradient)
        {
            if (ImGui.ColorEdit3($"{(glowMode == HonorificGlowMode.TwoColorGradient ? "First gradient color" : "Glow color")}##{id}Glow", ref glow))
            {
                setGlow(glow);
            }
        }

        if (glowMode == HonorificGlowMode.TwoColorGradient)
        {
            if (ImGui.ColorEdit3($"Second gradient color##{id}SecondGradientColor", ref gradientSecondColor))
            {
                setGradientSecondColor(gradientSecondColor);
            }
        }

        if (glowMode == HonorificGlowMode.PresetGradient)
        {
            DrawGradientPresetCombo(gradientColourSet, id, setGradientColourSet);
        }

        if (glowMode is HonorificGlowMode.PresetGradient or HonorificGlowMode.TwoColorGradient)
        {
            if (ImGui.BeginCombo($"Gradient animation##{id}GradientAnimation", gradientAnimationStyle.ToString()))
            {
                foreach (var style in Enum.GetValues<HonorificGradientAnimationStyle>())
                {
                    var selected = style == gradientAnimationStyle;
                    if (ImGui.Selectable(style.ToString(), selected))
                    {
                        setGradientAnimationStyle(style);
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }
        }
    }

    private void DrawGradientPresetCombo(int currentPreset, string id, Action<int> setGradientColourSet)
    {
        if (!ImGui.BeginCombo($"Gradient preset##{id}GradientPreset", GetGradientPresetLabel(currentPreset)))
        {
            return;
        }

        for (var preset = 0; preset < Configuration.HonorificGradientPresetNames.Length; preset++)
        {
            var selected = preset == currentPreset;
            if (ImGui.Selectable(GetGradientPresetLabel(preset), selected))
            {
                setGradientColourSet(preset);
            }

            if (selected)
            {
                ImGui.SetItemDefaultFocus();
            }
        }

        ImGui.EndCombo();
    }

    private static string GetGlowModeLabel(HonorificGlowMode mode)
    {
        return mode switch
        {
            HonorificGlowMode.Solid => "Solid glow",
            HonorificGlowMode.PresetGradient => "Preset gradient",
            HonorificGlowMode.TwoColorGradient => "Two-color gradient",
            _ => mode.ToString(),
        };
    }

    private static string GetGradientPresetLabel(int preset)
    {
        return preset >= 0 && preset < Configuration.HonorificGradientPresetNames.Length
            ? $"{preset}: {Configuration.HonorificGradientPresetNames[preset]}"
            : $"Unknown preset ({preset})";
    }

    private static void DrawDisabledWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.65f, 0.65f, 0.65f, 1.0f));
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private void DrawStatus()
    {
        ImGui.TextUnformatted("Current Honorific status");
        ImGui.TextWrapped(plugin.LastSummary);
        if (!string.IsNullOrWhiteSpace(plugin.LastTitle))
        {
            ImGui.TextUnformatted($"Honorific title: {plugin.LastTitle}");
        }

        if (!string.IsNullOrWhiteSpace(plugin.LastError))
        {
            ImGui.TextColored(new Vector4(1.0f, 0.2f, 0.2f, 1.0f), plugin.LastError);
        }
    }
}
