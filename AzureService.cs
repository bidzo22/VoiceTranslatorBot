using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Text.Json;

namespace VoiceTranslatorBot;

public class AzureService
{
    private readonly HttpClient _http = new();
    private readonly string _speechKey;
    private readonly string _speechRegion;
    private readonly string _translatorKey;
    private readonly string _translatorRegion;

    public AzureService(IConfiguration config)
    {
                _speechKey = config["Speech:Key"]?.Trim() ?? throw new InvalidOperationException("Не задано Speech:Key");
        _speechRegion = config["Speech:Region"]?.Trim() ?? throw new InvalidOperationException("Не задано Speech:Region");
        _translatorKey = config["Translator:Key"]?.Trim() ?? throw new InvalidOperationException("Не задано Translator:Key");
        _translatorRegion = config["Translator:Region"]?.Trim() ?? throw new InvalidOperationException("Не задано Translator:Region");
    }

    public async Task<string?> SpeechToTextAsync(Stream oggAudio, string locale)
    {
        var url = $"https://{_speechRegion}.stt.speech.microsoft.com/speech/recognition/conversation/cognitiveservices/v1?language={locale}&format=simple";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Ocp-Apim-Subscription-Key", _speechKey);
        request.Content = new StreamContent(oggAudio);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("audio/ogg; codecs=opus");

        using var response = await _http.SendAsync(request);
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new Exception($"Speech to Text: помилка {(int)response.StatusCode} {json}");

        using var doc = JsonDocument.Parse(json);
        var status = doc.RootElement.GetProperty("RecognitionStatus").GetString();
        if (status != "Success")
            return null;

        return doc.RootElement.GetProperty("DisplayText").GetString();
    }

    public async Task<string> TranslateAsync(string text, string from, string to)
    {
        var url = $"https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&from={from}&to={to}";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Ocp-Apim-Subscription-Key", _translatorKey);
        request.Headers.Add("Ocp-Apim-Subscription-Region", _translatorRegion);
        var body = JsonSerializer.Serialize(new[] { new { Text = text } });
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request);
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new Exception($"Translator: помилка {(int)response.StatusCode} {json}");

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement[0].GetProperty("translations")[0].GetProperty("text").GetString() ?? "";
    }

    public async Task<byte[]> TextToSpeechAsync(string text, Language language)
    {
        var url = $"https://{_speechRegion}.tts.speech.microsoft.com/cognitiveservices/v1";
        var ssml =
            $"<speak version='1.0' xml:lang='{language.Locale}'>" +
            $"<voice name='{language.Voice}'>{SecurityElement.Escape(text)}</voice>" +
            "</speak>";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Ocp-Apim-Subscription-Key", _speechKey);
        request.Headers.Add("X-Microsoft-OutputFormat", "ogg-48khz-16bit-mono-opus");
        request.Headers.Add("User-Agent", "VoiceTranslatorBot");
        request.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");

        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new Exception($"Text to Speech: помилка {(int)response.StatusCode} {error}");
        }

        return await response.Content.ReadAsByteArrayAsync();
    }
}