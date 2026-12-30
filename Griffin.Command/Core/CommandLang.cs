namespace Griffin.Command;

public enum CommandLanguage
{
    En,
    Zh,
    Ja,
    Es,
}

public static class CommandLang
{
    public static CommandLanguage Parse(string? value) =>
        TryParse(value, out CommandLanguage lang) ? lang : CommandLanguage.En;

    public static bool TryParse(string? value, out CommandLanguage language)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            language = CommandLanguage.En;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "zh":
            case "cn":
            case "zh-cn":
            case "zh_cn":
            case "chinese":
            case "中文":
            case "汉语":
            case "简体":
                language = CommandLanguage.Zh;
                return true;
            case "en":
            case "en-us":
            case "en_us":
            case "english":
            case "英文":
            case "英语":
            case "英語":
                language = CommandLanguage.En;
                return true;
            case "ja":
            case "jp":
            case "ja-jp":
            case "ja_jp":
            case "japanese":
            case "日本語":
            case "日文":
            case "日语":
                language = CommandLanguage.Ja;
                return true;
            case "es":
            case "es-es":
            case "es_es":
            case "spanish":
            case "español":
            case "espanol":
            case "西语":
            case "西班牙语":
            case "スペイン語":
                language = CommandLanguage.Es;
                return true;
            default:
                language = CommandLanguage.En;
                return false;
        }
    }

    public static string Code(CommandLanguage language) => language switch
    {
        CommandLanguage.Zh => "zh",
        CommandLanguage.En => "en",
        CommandLanguage.Ja => "ja",
        CommandLanguage.Es => "es",
        _ => "en",
    };

    /// <summary>Returns text in the single chosen language.</summary>
    public static string Format(CommandLanguage language, string zh, string en, string ja, string es) => language switch
    {
        CommandLanguage.Zh => zh,
        CommandLanguage.En => en,
        CommandLanguage.Ja => ja,
        CommandLanguage.Es => es,
        _ => en,
    };

    /// <summary>Alias for concise single-line localized replies.</summary>
    public static string Inline(CommandLanguage language, string zh, string en, string ja, string es) =>
        Format(language, zh, en, ja, es);
}
