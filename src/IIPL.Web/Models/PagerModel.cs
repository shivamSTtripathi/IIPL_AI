using Microsoft.AspNetCore.Http;

namespace IIPL.Web.Models;

public sealed record PagerModel(int Page, int TotalPages, IQueryCollection Query)
{
    public string UrlFor(int page)
    {
        var parts = Query.Where(q => !string.Equals(q.Key, "page", StringComparison.OrdinalIgnoreCase))
            .Select(q => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(q.Value.ToString()))
            .Append("page=" + page.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return "?" + string.Join("&", parts);
    }
}
