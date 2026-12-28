namespace FoyarrCompanion.Core;

/// <summary>Reads what an admin types as Seerr's address.</summary>
public static class SeerrAddress
{
    /// <summary>
    /// Accepts "http://seerr.example.com:5055", also with a path, without "http://" or with "/api/v1" at the end.
    /// The result always ends with a slash.
    /// </summary>
    public static bool TryParse(string? text, out Uri address)
    {
        address = null!;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 500)
        {
            return false;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0)
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/api/v1", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^"/api/v1".Length].TrimEnd('/');
        }

        address = new Uri(uri.GetLeftPart(UriPartial.Authority) + path + "/");
        return true;
    }

    /// <summary>A key is sent in a header, so only plain visible characters are possible.</summary>
    public static bool IsPossibleKey(string key)
        => key.Length is > 0 and <= 500 && key.All(c => c is > ' ' and < (char)127);
}
