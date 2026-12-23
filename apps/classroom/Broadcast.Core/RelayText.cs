using System.Globalization;
using System.Text.Json;

namespace Broadcast.Core;

public static class RelayText
{
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
        Array.AsReadOnly<(string, string)>([
            ("zh-CN", "简体中文"), ("en-US", "English"),
            ("zh-CN-fun", "搞笑简体中文"), ("en-US-fun", "Unhinged English"),
        ]);

    private const string DefaultLanguage = "zh-CN";
    private const string LanguageFile = "ui-language.txt";
    private static readonly Lazy<Dictionary<string, string>> English = new(() => LoadCatalog("en"));
    private static readonly Lazy<Dictionary<string, string>> FunnyChinese = new(() => LoadCatalog("zh-fun"));
    private static readonly Lazy<Dictionary<string, string>> UnhingedEnglish = new(() => LoadCatalog("en-fun"));
    private static string _current = DefaultLanguage;
    public static string Language => Volatile.Read(ref _current);

    public static string LoadLanguage(string? folder = null)
    {
        try { return Normalize(File.ReadAllText(Path.Combine(folder ?? RelayProfile.Folder, LanguageFile)).Trim()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DefaultLanguage; }
    }

    public static void SaveLanguage(string language, string? folder = null)
    {
        folder ??= RelayProfile.Folder;
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, LanguageFile);
        var temporary = target + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temporary, Normalize(language));
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static void UseLanguage(string language)
    {
        language = Normalize(language);
        Volatile.Write(ref _current, language);
        var culture = Culture(language);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = culture;
    }

    public static string L(string text) => In(Language, text);

    public static string L(string text, params object?[] args)
    {
        var language = Language;
        return string.Format(Culture(language), In(language, text), args);
    }

    public static string In(string language, string text)
    {
        if (language == "zh-CN-fun") return FunnyChinese.Value.GetValueOrDefault(text, text);
        if (language == "en-US-fun" && UnhingedEnglish.Value.TryGetValue(text, out var playful)) return playful;
        return language is "en-US" or "en-US-fun" ? English.Value.GetValueOrDefault(text, text) : text;
    }

    private static string Normalize(string language) =>
        Languages.Any(item => item.Code == language) ? language : DefaultLanguage;

    private static CultureInfo Culture(string language) =>
        CultureInfo.GetCultureInfo(language is "en-US" or "en-US-fun" ? "en-US" : "zh-CN");

    private static Dictionary<string, string> LoadCatalog(string file)
    {
        using var stream = typeof(RelayText).Assembly.GetManifestResourceStream($"Broadcast.Core.Locales.{file}.json")
            ?? throw new InvalidOperationException($"Missing locale catalog: {file}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
