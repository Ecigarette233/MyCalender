using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyCalender;

internal sealed class HolidayCalendar
{
    internal sealed record Holiday(DateTime Date, string Name, bool IsOffDay);
    private sealed record Schedule(int Year, Holiday[] Days);
    private static readonly Lazy<HttpClient> Client = new(()=>new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 256000
    });
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<int, Dictionary<DateTime, Holiday>> years = [];
    private readonly Dictionary<int, DateTime> retry = [];
    private readonly HashSet<int> loading = [];
    public event Action? Changed;
    public string Status { get; private set; } = "节假日数据来自 holiday-cn";

    private static string PathFor(int year) => Path.Combine(Storage.Folder, $"holidays-{year}.json");

    private static Dictionary<DateTime, Holiday> Parse(string text, int year)
    {
        var schedule = JsonSerializer.Deserialize<Schedule>(text, Json);
        if (schedule == null || schedule.Year != year || schedule.Days == null ||
            schedule.Days.Length is < 1 or > 366 ||
            schedule.Days.Any(d => d == null || d.Date.Year != year || string.IsNullOrWhiteSpace(d.Name)) ||
            schedule.Days.Select(d => d.Date).Distinct().Count() != schedule.Days.Length)
            throw new JsonException();
        return schedule.Days.ToDictionary(d => d.Date);
    }

    public Holiday? Get(DateTime date)
    {
        if (!years.TryGetValue(date.Year, out var entries))
        {
            entries = [];
            foreach (string path in new[] { PathFor(date.Year),
                Path.Combine(AppContext.BaseDirectory, "Holidays", date.Year + ".json") })
            {
                if (!File.Exists(path)) continue;
                try { entries = Parse(File.ReadAllText(path), date.Year); break; }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
            }
            years[date.Year] = entries;
        }
        return entries.TryGetValue(date, out var holiday) ? holiday : null;
    }

    public bool IsWorkday(DateTime date) => Get(date) is Holiday h
        ? !h.IsOffDay : date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public async Task Refresh(int year, bool force = false)
    {
        string path = PathFor(year);
        if (!force && (retry.TryGetValue(year, out var after) && after > DateTime.UtcNow ||
            (years.TryGetValue(year, out var cached) && cached.Count > 0 &&
             File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-1)))) return;
        if (!loading.Add(year)) return;
        try
        {
            foreach (string source in new[] {
                "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/",
                "https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/" })
            {
                try
                {
                    string json = await Client.Value.GetStringAsync(source + year + ".json");
                    var entries = Parse(json, year);
                    // The user may have relocated the data folder while the request was pending.
                    path = PathFor(year);
                    Directory.CreateDirectory(Storage.Folder);
                    File.WriteAllText(path + ".tmp", json);
                    Storage.ReplaceFile(path);
                    bool changed = !years.TryGetValue(year, out var old) || old.Count != entries.Count ||
                        entries.Any(pair => !old.TryGetValue(pair.Key,out var previous) || previous != pair.Value);
                    years[year] = entries;
                    Status = $"{year} 年放假安排已更新";
                    if (changed) Changed?.Invoke();
                    return;
                }
                catch (Exception error) when (error is HttpRequestException or TaskCanceledException
                    or IOException or UnauthorizedAccessException or JsonException) { }
            }
            Status = Get(new DateTime(year,1,1)) != null || years[year].Count > 0
                ? $"{year} 年更新失败，继续使用本地数据" : $"暂无 {year} 年数据";
            retry[year] = DateTime.UtcNow.AddHours(1);
        }
        finally { loading.Remove(year); }
    }
}

