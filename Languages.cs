namespace VoiceTranslatorBot;

public record Language(string Code, string Name, string Locale, string Voice);

public static class Languages
{
    public static readonly Language[] All =
    [
        new("uk", "🇺🇦 Українська", "uk-UA", "uk-UA-PolinaNeural"),
        new("en", "🇬🇧 English",    "en-US", "en-US-JennyNeural"),
        new("pl", "🇵🇱 Polski",     "pl-PL", "pl-PL-ZofiaNeural"),
        new("de", "🇩🇪 Deutsch",    "de-DE", "de-DE-KatjaNeural"),
        new("fr", "🇫🇷 Français",   "fr-FR", "fr-FR-DeniseNeural"),
        new("es", "🇪🇸 Español",    "es-ES", "es-ES-ElviraNeural"),
        new("it", "🇮🇹 Italiano",   "it-IT", "it-IT-ElsaNeural"),
    ];

    public static Language Get(string code) => All.First(l => l.Code == code);
}