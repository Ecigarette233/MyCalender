using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyCalender;

internal static class Updates
{
    private const string Endpoint="https://api.github.com/repos/Ecigarette233/MyCalender/releases/latest";
    public const string Releases="https://github.com/Ecigarette233/MyCalender/releases/latest";
    public static readonly Version Current=typeof(App).Assembly.GetName().Version!;
    public static string Tag(Version version) => "v"+version.ToString(version.Build>0 ? 3 : 2);

    internal static Version? StableVersion(string json)
    {
        using var document=JsonDocument.Parse(json);
        var root=document.RootElement;
        if (root.ValueKind!=JsonValueKind.Object ||
            !root.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
            !root.TryGetProperty("prerelease",out var preview) || preview.ValueKind!=JsonValueKind.False ||
            !root.TryGetProperty("tag_name",out var tag) || tag.ValueKind!=JsonValueKind.String) return null;
        string name=tag.GetString()!;
        if (!name.StartsWith("v",StringComparison.Ordinal) ||
            !Version.TryParse(name.Substring(1),out var v) || v.Revision>=0) return null;
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build));
    }

    public static async Task<Version?> Latest()
    {
        try
        {
            using var client=new HttpClient { Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=512000 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MyCalender/"+Current.ToString(3));
            return StableVersion(await client.GetStringAsync(Endpoint).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }
}
