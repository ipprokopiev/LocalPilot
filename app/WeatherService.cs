using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    static string Sky(int code) => code switch { 0 => "ясно", 1 => "предимно ясно", 2 => "разкъсана облачност", 3 => "облачно", 45 or 48 => "мъгла", >= 51 and <= 57 => "ръмеж", >= 61 and <= 67 => "дъжд", >= 71 and <= 77 => "сняг", >= 80 and <= 82 => "краткотраен дъжд", 85 or 86 => "снеговалеж", >= 95 => "гръмотевични бури", _ => "променливо" };
    static async Task<string> Forecast(string city, int day, CancellationToken ct)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
        var geo = await client.GetFromJsonAsync<JsonObject>("https://geocoding-api.open-meteo.com/v1/search?count=1&language=bg&name=" + Uri.EscapeDataString(city), ct);
        var loc = geo?["results"]?[0] ?? throw new Exception("Не открих този град. Опитай отново с името на града.");
        var data = await client.GetFromJsonAsync<JsonObject>($"https://api.open-meteo.com/v1/forecast?latitude={loc["latitude"]}&longitude={loc["longitude"]}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,weather_code&timezone=auto&forecast_days=3", ct);
        var d = data!["daily"]!; var now = data["current"]!;
        var heading = $"{loc["name"]}, {loc["country"]}   •   {d["time"]![day]}\n";
        if (day == 0) heading += $"Към {now["time"]!.ToString().Split('T')[1]} местно време е {now["temperature_2m"]} °C, {Sky((int)now["weather_code"]!)}.\n";
        var rain = d["precipitation_probability_max"]![day];
        return heading + $"Прогноза за деня — {Sky((int)d["weather_code"]![day]!)}, от {d["temperature_2m_min"]![day]} до {d["temperature_2m_max"]![day]} °C." + (rain == null ? "" : $"\nМаксимална вероятност за валежи {rain}%.") + "\n\nИзточник • Open-Meteo";
    }
    string homeCity = "";
    bool waitingCity;
    int pendingDay;
    string pendingWeather = "";
    static bool WeatherQuestion(string q) => System.Text.RegularExpressions.Regex.IsMatch(q, @"(?i)\b(времето|прогнозата за времето|ще вали|вали ли|колко градуса|температурата навън|ще има ли дъжд|ще има ли сняг)\b") && !System.Text.RegularExpressions.Regex.IsMatch(q, @"(?i)времето (за|на)|пътуване във времето|машина на времето");
    static string CityIn(string q)
    {
        var match = System.Text.RegularExpressions.Regex.Match(q, @"(?i)\b(?:във|в|за|град|гр\.)\s+(?!времето\b)([\p{L}.-]+(?:\s+[\p{L}.-]+){0,3})");
        return System.Text.RegularExpressions.Regex.Split(match.Groups[1].Value, @"(?i)\b(днес|утре|вдругиден|сега|тази|сутринта|следобед|и|през|ще|какво|вали|в момента)\b")[0].Trim(' ', '.');
    }
}
