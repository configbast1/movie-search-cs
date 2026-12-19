using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var config = Config.Load();

Console.WriteLine("=== Пошук інформації про фільм (OMDb) ===");

var apiKey = config.Get("OMDB_API_KEY");
if (string.IsNullOrWhiteSpace(apiKey))
{
    Console.WriteLine("Не задано OMDB_API_KEY. Дивіться README.md та config.example.");
    return 1;
}

string title = args.Length > 0 ? string.Join(' ', args) : "";
if (string.IsNullOrWhiteSpace(title))
{
    Console.Write("Введіть назву фільму (англійською): ");
    title = Console.ReadLine()?.Trim() ?? "";
}
if (title.Length == 0)
{
    Console.WriteLine("Назву не введено.");
    return 1;
}

Movie? movie;
try
{
    movie = await OmdbClient.FindAsync(config.Get("OMDB_URL") ?? "https://www.omdbapi.com/", apiKey, title);
}
catch (Exception ex)
{
    Console.WriteLine($"Помилка запиту: {ex.Message}");
    return 1;
}

if (movie is null)
{
    Console.WriteLine("Фільм не знайдено.");
    return 0;
}

Console.WriteLine();
Console.WriteLine(movie.ToText());

Console.Write("Надіслати результат листом? (y/n): ");
var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
if (answer is not ("y" or "yes" or "т" or "так" or "д" or "да"))
{
    Console.WriteLine("Лист не надсилається.");
    return 0;
}

var to = config.Get("MAIL_TO") ?? "sunmeatrich@gmail.com";
Console.WriteLine($"Адресат: {to}");
Console.Write($"Заголовок листа [Інформація про фільм: {movie.Title}]: ");
var subject = Console.ReadLine()?.Trim();
if (string.IsNullOrEmpty(subject)) subject = $"Інформація про фільм: {movie.Title}";
Console.Write("Текст листа [Результати пошуку у вкладенні та нижче.]: ");
var text = Console.ReadLine()?.Trim();
if (string.IsNullOrEmpty(text)) text = "Результати пошуку у вкладенні та нижче.";

Console.Write($"Надіслати лист «{subject}» на {to}? (y/n): ");
var confirm = Console.ReadLine()?.Trim().ToLowerInvariant();
if (confirm is not ("y" or "yes" or "т" or "так" or "д" or "да"))
{
    Console.WriteLine("Скасовано.");
    return 0;
}

try
{
    Mailer.Send(config, to, subject, text, movie);
    Console.WriteLine("Лист надіслано.");
}
catch (Exception ex)
{
    Console.WriteLine($"Не вдалося надіслати лист: {ex.Message}");
    return 1;
}
return 0;

// ---------- допоміжні типи ----------

record Movie(string Title, string Year, string Rated, string Released, string Runtime,
    string Genre, string Director, string Writer, string Actors, string Plot,
    string Language, string Country, string Awards, string Poster,
    string ImdbRating, string ImdbVotes, string ImdbId, List<(string Source, string Value)> Ratings)
{
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Назва:     {Title}");
        sb.AppendLine($"Рік:       {Year}");
        sb.AppendLine($"Жанр:      {Genre}");
        sb.AppendLine($"Режисер:   {Director}");
        sb.AppendLine($"Актори:    {Actors}");
        sb.AppendLine($"Тривалість: {Runtime}");
        sb.AppendLine($"Країна:    {Country}");
        sb.AppendLine($"Мова:      {Language}");
        sb.AppendLine($"Нагороди:  {Awards}");
        sb.AppendLine($"Рейтинг IMDb: {ImdbRating} ({ImdbVotes} голосів)");
        foreach (var (s, v) in Ratings) sb.AppendLine($"  {s}: {v}");
        sb.AppendLine($"Сюжет:     {Plot}");
        sb.AppendLine($"Посилання: https://www.imdb.com/title/{ImdbId}/");
        return sb.ToString();
    }

    public string ToHtml()
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        var rows = new (string, string)[]
        {
            ("Назва", Title), ("Рік", Year), ("Жанр", Genre), ("Режисер", Director),
            ("Сценарист", Writer), ("Актори", Actors), ("Тривалість", Runtime),
            ("Країна", Country), ("Мова", Language), ("Нагороди", Awards),
            ("Вікова категорія", Rated), ("Дата виходу", Released),
            ("Рейтинг IMDb", $"{ImdbRating} ({ImdbVotes} голосів)"),
            ("Сюжет", Plot),
        };
        var sb = new StringBuilder();
        sb.Append("<html><body style=\"font-family:Segoe UI,Arial,sans-serif;color:#222\">");
        sb.Append($"<h2>{E(Title)} ({E(Year)})</h2>");
        if (Poster.StartsWith("http")) sb.Append($"<img src=\"{E(Poster)}\" alt=\"Постер\" style=\"max-width:240px\"><br>");
        sb.Append("<table cellpadding=\"6\" style=\"border-collapse:collapse\">");
        foreach (var (k, v) in rows)
            sb.Append($"<tr><td style=\"border:1px solid #ccc;background:#f2f2f2\"><b>{E(k)}</b></td><td style=\"border:1px solid #ccc\">{E(v)}</td></tr>");
        foreach (var (s, v) in Ratings)
            sb.Append($"<tr><td style=\"border:1px solid #ccc;background:#f2f2f2\"><b>Рейтинг: {E(s)}</b></td><td style=\"border:1px solid #ccc\">{E(v)}</td></tr>");
        sb.Append("</table>");
        sb.Append($"<p><a href=\"https://www.imdb.com/title/{E(ImdbId)}/\">Сторінка на IMDb</a></p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}

static class OmdbClient
{
    public static async Task<Movie?> FindAsync(string baseUrl, string apiKey, string title)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var url = $"{baseUrl.TrimEnd('/')}/?apikey={Uri.EscapeDataString(apiKey)}&t={Uri.EscapeDataString(title)}&plot=full";
        var json = await http.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string S(string n) => r.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

        if (S("Response") != "True")
        {
            var err = S("Error");
            if (err.Contains("not found", StringComparison.OrdinalIgnoreCase)) return null;
            throw new Exception(err.Length > 0 ? err : "невідома відповідь сервера");
        }

        var ratings = new List<(string, string)>();
        if (r.TryGetProperty("Ratings", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var x in arr.EnumerateArray())
                ratings.Add((x.GetProperty("Source").GetString() ?? "", x.GetProperty("Value").GetString() ?? ""));

        return new Movie(S("Title"), S("Year"), S("Rated"), S("Released"), S("Runtime"), S("Genre"),
            S("Director"), S("Writer"), S("Actors"), S("Plot"), S("Language"), S("Country"),
            S("Awards"), S("Poster"), S("imdbRating"), S("imdbVotes"), S("imdbID"), ratings);
    }
}

static class Mailer
{
    public static void Send(Config c, string to, string subject, string text, Movie movie)
    {
        var host = c.Get("SMTP_HOST") ?? "smtp.gmail.com";
        var port = int.Parse(c.Get("SMTP_PORT") ?? "587");
        var user = c.Get("SMTP_USER") ?? throw new Exception("не задано SMTP_USER");
        var pass = c.Get("SMTP_PASS") ?? throw new Exception("не задано SMTP_PASS");
        var from = c.Get("MAIL_FROM") ?? user;

        var html = movie.ToHtml();
        using var msg = new MailMessage(from, to)
        {
            Subject = subject,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = true,
            Body = $"<p>{WebUtility.HtmlEncode(text)}</p>{html}",
        };
        var bytes = new MemoryStream(Encoding.UTF8.GetBytes(html));
        msg.Attachments.Add(new Attachment(bytes, "movie.html", "text/html"));

        using var smtp = new SmtpClient(host, port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(user, pass),
        };
        smtp.Send(msg);
    }
}

class Config
{
    readonly Dictionary<string, string> _file = new();

    public static Config Load()
    {
        var c = new Config();
        foreach (var path in new[] { "config.env", Path.Combine(AppContext.BaseDirectory, "config.env") })
        {
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadAllLines(path))
            {
                var l = line.Trim();
                if (l.Length == 0 || l.StartsWith('#')) continue;
                var i = l.IndexOf('=');
                if (i > 0) c._file[l[..i].Trim()] = l[(i + 1)..].Trim().Trim('"');
            }
            break;
        }
        return c;
    }

    // змінні середовища мають пріоритет над файлом
    public string? Get(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(v)) return v;
        return _file.TryGetValue(name, out var f) && !string.IsNullOrWhiteSpace(f) ? f : null;
    }
}
