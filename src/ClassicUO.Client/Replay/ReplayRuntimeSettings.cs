// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using Microsoft.Xna.Framework;
using Uo.Replay;

namespace ClassicUO.Replay;

// Cold setup and explicit setting events only. Header slots retain T2's types, names and exact float bits.
internal static class ReplayRuntimeSettings
{
    internal static Settings Settings(IReadOnlyList<ReplaySetting> inventory)
    {
        var settings = new Settings { ReplaySchedule = true };
        foreach (var value in inventory) Apply(settings, value);
        return settings;
    }

    internal static Profile Profile(IReadOnlyList<ReplaySetting> inventory)
    {
        var profile = new Profile();
        foreach (var value in inventory) Apply(profile, value);
        return profile;
    }

    internal static void Apply(Settings target, ReplaySetting value)
    {
        if (value.Key == "world_renderer_override")
        {
            ReplayAdmission.Require(string.IsNullOrEmpty(Configuration.Settings.WorldRendererOverride) &&
                value.Value is "null" or "\"\"", "runtime renderer override conflict");
            return;
        }
        ApplyCore(target, typeof(Settings), value, true);
    }
    internal static void Apply(Profile target, ReplaySetting value)
    {
        if (value.Key == "JournalTabs")
        {
            using var document = JsonDocument.Parse(value.Value);
            target.JournalTabs.Clear();
            foreach (var tab in document.RootElement.EnumerateArray())
            {
                var types = new MessageType[tab[1].GetArrayLength()];
                for (int i = 0; i < types.Length; i++) types[i] = (MessageType)tab[1][i].GetByte();
                target.JournalTabs.Add(tab[0].GetString(), types);
            }
            return;
        }
        ApplyCore(target, typeof(Profile), value, false);
    }

    private static void ApplyCore(object target,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type,
        ReplaySetting value, bool settings)
    {
        var selected = FindProperty(type, value.Key, settings);
        ReplayAdmission.Require(selected?.SetMethod != null, "unmapped runtime setting/profile field: " + value.Key);
        selected.SetValue(target, Decode(value, selected.PropertyType, settings));
    }

    internal static string ActionText(ReplaySetting definition, ReadOnlySpan<byte> bytes, bool settings)
    {
        string text = ReplayAdmission.StrictUtf8.GetString(bytes);
        if (definition.Key is "world_renderer" or "world_renderer_resolved") return text;
        var property = FindProperty(settings ? typeof(Settings) : typeof(Profile), definition.Key, settings);
        ReplayAdmission.Require(property != null, "unmapped text action");
        return property.PropertyType == typeof(string)
            ? JsonSerializer.Serialize(text, ReplayIdentityJsonContext.Default.String) : text;
    }

    private static PropertyInfo FindProperty(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type, string wanted, bool settings)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            string key = settings ? property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name : property.Name;
            if (settings && property.Name == nameof(Configuration.Settings.WorldRenderer)) key = "world_renderer_resolved";
            if (key == wanted) return property;
        }
        return null;
    }

    private static object Decode(ReplaySetting value, Type type, bool settings)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (value.Type == ReplayValueType.FloatBits)
            return BitConverter.UInt32BitsToSingle(uint.Parse(value.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        if (value.Type == ReplayValueType.Text)
        {
            if (value.Key is "world_renderer" or "world_renderer_resolved") return value.Value;
            using var document = JsonDocument.Parse(value.Value);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Null) return null;
            if (underlying == typeof(string)) return root.GetString();
            if (underlying == typeof(Point)) return new Point(root[0].GetInt32(), root[1].GetInt32());
            var context = settings ? (JsonSerializerContext)SettingsJsonContext.RealDefault : ProfileJsonContext.Default;
            var metadata = context.GetTypeInfo(type);
            ReplayAdmission.Require(metadata != null, "unregistered setting/profile value type: " + value.Key);
            return JsonSerializer.Deserialize(value.Value, metadata);
        }
        if (underlying.IsEnum) return Enum.ToObject(underlying, long.Parse(value.Value, CultureInfo.InvariantCulture));
        return Convert.ChangeType(value.Value, underlying, CultureInfo.InvariantCulture);
    }
}
#endif
