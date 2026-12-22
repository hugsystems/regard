using System.Text.RegularExpressions;
using Regard.Localization;

namespace Regard.Core.Services;

/// <summary>
/// The only place that turns a stored attachment name into a path. A stored name comes from the database (and so from a restored
/// backup), never trust it: it must look like the names Regard generates (hex id plus an optional short extension) and the resulting
/// full path must lie directly inside <c>attachments\</c>.
/// </summary>
public static class AttachmentPaths
{
    private static readonly Regex Pattern = new(@"^[0-9a-f]{8,64}(\.[A-Za-z0-9]{1,10})?\z", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsValidStoredName(string? storedName) =>
        storedName != null && Pattern.IsMatch(storedName) && Path.GetFileName(storedName) == storedName;

    /// <summary>The full path inside <paramref name="attachmentsDir"/>, or null when the name is not a valid stored name.</summary>
    public static string? TryResolve(string attachmentsDir, string? storedName)
    {
        if (!IsValidStoredName(storedName)) return null;
        var root = Path.GetFullPath(attachmentsDir).TrimEnd('\\', '/');
        var full = Path.GetFullPath(Path.Combine(root, storedName!));
        var inside = string.Equals(Path.GetDirectoryName(full), root, StringComparison.OrdinalIgnoreCase);
        return inside ? full : null;
    }

    /// <exception cref="InvalidDataException">The stored name is not valid (damaged or manipulated database).</exception>
    public static string Resolve(string attachmentsDir, string? storedName) =>
        TryResolve(attachmentsDir, storedName)
        ?? throw new InvalidDataException(Loc.Format("Attachment.Error.StoredName", storedName));

    /// <summary>The extension to store for a file name: lower case, letters and digits only, at most 10; otherwise none.</summary>
    public static string StoredExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName.Trim().TrimEnd('.', ' ')).ToLowerInvariant();
        return Regex.IsMatch(ext, @"^\.[a-z0-9]{1,10}\z", RegexOptions.CultureInvariant) ? ext : "";
    }
}
