using System.Text.Json;
using System.Collections.Concurrent;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using VoiceTranslatorBot;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var token = app.Configuration["Telegram:Token"]?.Trim() ?? throw new InvalidOperationException("Не задано Telegram:Token");
var bot = new TelegramBotClient(token);
var azure = new AzureService(app.Configuration);
var settings = new ConcurrentDictionary<long, UserSettings>();

UserSettings GetSettings(long chatId) => settings.GetOrAdd(chatId, _ => new UserSettings());

string SettingsText(UserSettings s) =>
    $"🎤 Мова голосового: {Languages.Get(s.From).Name}\n🌍 Мова перекладу: {Languages.Get(s.To).Name}";

InlineKeyboardMarkup LanguageKeyboard(string prefix) =>
    new(Languages.All
        .Select(l => InlineKeyboardButton.WithCallbackData(l.Name, $"{prefix}:{l.Code}"))
        .Chunk(2));

async Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken ct)
{
    long? chatId = update.Message?.Chat.Id ?? update.CallbackQuery?.Message?.Chat.Id;
    try
    {
        if (update.CallbackQuery is { } callback)
            await HandleCallbackAsync(callback, ct);
        else if (update.Message is { } message)
            await HandleMessageAsync(message, ct);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Помилка обробки повідомлення");
        if (chatId is not null)
            await bot.SendMessage(chatId.Value, "❌ Сталася помилка, спробуй ще раз.", cancellationToken: ct);
    }
}

async Task HandleMessageAsync(Message message, CancellationToken ct)
{
    var chatId = message.Chat.Id;
    var s = GetSettings(chatId);

    if (message.Voice is { } voice)
    {
        await HandleVoiceAsync(chatId, voice, s, ct);
        return;
    }

    if (string.IsNullOrWhiteSpace(message.Text))
        return;

    switch (message.Text.Split(' ', '@')[0])
    {
        case "/start":
        case "/help":
            await bot.SendMessage(chatId,
                "👋 Привіт! Я голосовий перекладач.\n\n" +
                "Надішли мені голосове повідомлення, і я:\n" +
                "1. Розпізнаю текст\n" +
                "2. Перекладу його\n" +
                "3. Озвучу переклад голосом\n\n" +
                SettingsText(s) + "\n\n" +
                "/from - вибрати мову, якою ти говориш\n" +
                "/to - вибрати мову перекладу\n" +
                "/swap - поміняти мови місцями\n" +
                "/settings - поточні налаштування",
                cancellationToken: ct);
            break;

        case "/from":
            await bot.SendMessage(chatId, "🎤 Якою мовою ти говориш?", replyMarkup: LanguageKeyboard("from"), cancellationToken: ct);
            break;

        case "/to":
            await bot.SendMessage(chatId, "🌍 На яку мову перекладати?", replyMarkup: LanguageKeyboard("to"), cancellationToken: ct);
            break;

        case "/swap":
            (s.From, s.To) = (s.To, s.From);
            await bot.SendMessage(chatId, "🔄 Мови поміняно місцями\n\n" + SettingsText(s), cancellationToken: ct);
            break;

        case "/settings":
            await bot.SendMessage(chatId, SettingsText(s), cancellationToken: ct);
            break;

        default:
            if (message.Text.StartsWith('/'))
                await bot.SendMessage(chatId, "Невідома команда. Напиши /help", cancellationToken: ct);
            else
                await TranslateAndReplyAsync(chatId, message.Text, "📝 Текст", s, ct);
            break;
    }
}

async Task HandleVoiceAsync(long chatId, Voice voice, UserSettings s, CancellationToken ct)
{
    if (voice.Duration > 60)
    {
        await bot.SendMessage(chatId, "⚠️ Голосове має бути не довше 60 секунд.", cancellationToken: ct);
        return;
    }

    await bot.SendChatAction(chatId, ChatAction.Typing, cancellationToken: ct);

    using var audio = new MemoryStream();
    await bot.GetInfoAndDownloadFile(voice.FileId, audio, ct);
    audio.Position = 0;

    var source = Languages.Get(s.From);
    var recognized = await azure.SpeechToTextAsync(audio, source.Locale);

    if (string.IsNullOrWhiteSpace(recognized))
    {
        await bot.SendMessage(chatId,
            $"😕 Не вдалося розпізнати мову. Перевір, що говориш мовою {source.Name}, або зміни її через /from",
            cancellationToken: ct);
        return;
    }

    await TranslateAndReplyAsync(chatId, recognized, "🎤 Розпізнано", s, ct);
}

async Task TranslateAndReplyAsync(long chatId, string text, string title, UserSettings s, CancellationToken ct)
{
    var source = Languages.Get(s.From);
    var target = Languages.Get(s.To);

    var translated = source.Code == target.Code
        ? text
        : await azure.TranslateAsync(text, source.Code, target.Code);

    await bot.SendMessage(chatId,
        $"{title} ({source.Name}):\n{text}\n\n🌍 Переклад ({target.Name}):\n{translated}",
        cancellationToken: ct);

    await bot.SendChatAction(chatId, ChatAction.RecordVoice, cancellationToken: ct);

    var speech = await azure.TextToSpeechAsync(translated, target);
    using var voiceStream = new MemoryStream(speech);
    await bot.SendVoice(chatId, InputFile.FromStream(voiceStream, "translation.ogg"), cancellationToken: ct);
}

async Task HandleCallbackAsync(CallbackQuery callback, CancellationToken ct)
{
    if (callback.Message is null || callback.Data is null)
        return;

    var chatId = callback.Message.Chat.Id;
    var s = GetSettings(chatId);
    var parts = callback.Data.Split(':');

    if (parts.Length == 2 && Languages.All.Any(l => l.Code == parts[1]))
    {
        if (parts[0] == "from") s.From = parts[1];
        if (parts[0] == "to") s.To = parts[1];
    }

    await bot.AnswerCallbackQuery(callback.Id, "Збережено ✅", cancellationToken: ct);
    await bot.EditMessageText(chatId, callback.Message.MessageId,
        "✅ Налаштування змінено\n\n" + SettingsText(s) + "\n\nТепер надішли голосове 🎤",
        cancellationToken: ct);
}

Task HandleErrorAsync(ITelegramBotClient client, Exception ex, HandleErrorSource source, CancellationToken ct)
{
    app.Logger.LogError(ex, "Помилка Telegram ({Source})", source);
    return Task.CompletedTask;
}

await bot.SetMyCommands(
[
    new BotCommand { Command = "start", Description = "Почати роботу" },
    new BotCommand { Command = "from", Description = "Мова, якою я говорю" },
    new BotCommand { Command = "to", Description = "Мова перекладу" },
    new BotCommand { Command = "swap", Description = "Поміняти мови місцями" },
    new BotCommand { Command = "settings", Description = "Поточні налаштування" },
]);
var webhookUrl = app.Configuration["Telegram:WebhookUrl"]?.Trim();
var webhookSecret = app.Configuration["Telegram:WebhookSecret"]?.Trim();
UpdateType[] allowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery];

if (string.IsNullOrEmpty(webhookUrl))
{
    await bot.DeleteWebhook();
    bot.StartReceiving(
        HandleUpdateAsync,
        HandleErrorAsync,
        new ReceiverOptions { AllowedUpdates = allowedUpdates },
        app.Lifetime.ApplicationStopping);
    app.Logger.LogInformation("Режим: polling");
}
else
{
    await bot.SetWebhook($"{webhookUrl.TrimEnd('/')}/webhook",
        allowedUpdates: allowedUpdates,
        secretToken: webhookSecret);

    app.MapPost("/webhook", async (HttpRequest request) =>
    {
        if (!string.IsNullOrEmpty(webhookSecret) &&
            request.Headers["X-Telegram-Bot-Api-Secret-Token"] != webhookSecret)
            return Results.Unauthorized();

        var update = await JsonSerializer.DeserializeAsync<Update>(request.Body, JsonBotAPI.Options);
        if (update is not null)
            _ = Task.Run(() => HandleUpdateAsync(bot, update, CancellationToken.None));

        return Results.Ok();
    });
    app.Logger.LogInformation("Режим: webhook {Url}", webhookUrl);
}

var me = await bot.GetMe();
app.Logger.LogInformation("Бот @{Username} запущено", me.Username);

app.MapGet("/", () => $"Voice Translator Bot @{me.Username} працює ✅");

app.Run();


