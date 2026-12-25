using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinpoint.Core.Models;

public enum DisplayLanguage
{
    Chinese,
    English
}

[JsonConverter(typeof(AppLanguageJsonConverter))]
public enum AppLanguage
{
    System,
    Chinese,
    English
}

public static class AppLanguageExtensions
{
    public static string ToWireValue(this AppLanguage language) => language switch
    {
        AppLanguage.System => "system",
        AppLanguage.Chinese => "zh-Hans",
        AppLanguage.English => "en",
        _ => "system"
    };

    public static AppLanguage FromWireValue(string? value) => value switch
    {
        "zh-Hans" => AppLanguage.Chinese,
        "en" => AppLanguage.English,
        _ => AppLanguage.System
    };

    public static string DisplayName(this AppLanguage language) => language switch
    {
        AppLanguage.System => L.Tr("跟随系统", "Same as System"),
        AppLanguage.Chinese => "简体中文",
        AppLanguage.English => "English",
        _ => "System"
    };

    public static DisplayLanguage Resolved(this AppLanguage language, IReadOnlyList<string>? preferredLanguages = null)
    {
        return language switch
        {
            AppLanguage.Chinese => DisplayLanguage.Chinese,
            AppLanguage.English => DisplayLanguage.English,
            _ => ResolveSystem(preferredLanguages)
        };
    }

    private static DisplayLanguage ResolveSystem(IReadOnlyList<string>? preferredLanguages)
    {
        var first = preferredLanguages is { Count: > 0 }
            ? preferredLanguages[0]
            : CultureInfo.CurrentUICulture.Name;
        return first.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? DisplayLanguage.Chinese
            : DisplayLanguage.English;
    }
}

public sealed class AppLanguageJsonConverter : JsonConverter<AppLanguage>
{
    public override AppLanguage Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => AppLanguageExtensions.FromWireValue(reader.GetString());

    public override void Write(Utf8JsonWriter writer, AppLanguage value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToWireValue());
}

public static class Localization
{
    private static readonly object Gate = new();
    private static DisplayLanguage _current = AppLanguage.System.Resolved();
    private static readonly AsyncLocal<DisplayLanguage?> OverrideLanguage = new();

    public static DisplayLanguage Current
    {
        get
        {
            var scoped = OverrideLanguage.Value;
            if (scoped.HasValue)
            {
                return scoped.Value;
            }
            lock (Gate)
            {
                return _current;
            }
        }
    }

    public static void Use(DisplayLanguage language)
    {
        lock (Gate)
        {
            _current = language;
        }
    }

    public static T WithLanguage<T>(DisplayLanguage language, Func<T> operation)
    {
        var previous = OverrideLanguage.Value;
        OverrideLanguage.Value = language;
        try
        {
            return operation();
        }
        finally
        {
            OverrideLanguage.Value = previous;
        }
    }

    public static void WithLanguage(DisplayLanguage language, Action operation)
    {
        var previous = OverrideLanguage.Value;
        OverrideLanguage.Value = language;
        try
        {
            operation();
        }
        finally
        {
            OverrideLanguage.Value = previous;
        }
    }
}

public static class L
{
    public static string Tr(string chinese, string english)
        => Localization.Current == DisplayLanguage.English ? english : chinese;
}
