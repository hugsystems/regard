using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// Texts (in the current language) for technical errors. Used by the CLI, the automatic backup (<c>lastResult</c>) and the app's error bars, so no
/// .NET type name or English framework text ever reaches a user.
/// </summary>
public static partial class UserMessages
{
    // Win32 error codes in the low word of an IOException.HResult
    private const int ErrorSharingViolation = 0x20, ErrorLockViolation = 0x21, ErrorHandleDiskFull = 0x27, ErrorFileExists = 0x50, ErrorAlreadyExists = 0xB7, ErrorNetworkNameDeleted = 0x40, ErrorBadNetPath = 0x35, ErrorBadNetName = 0x43, ErrorDiskFull = 0x70, ErrorNetworkUnreachable = 0x4CF,
        ErrorAccessDenied = 0x5, ErrorWriteProtect = 0x13, ErrorNotReady = 0x15;

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex QuotedPath();

    /// <summary>
    /// A short sentence for <paramref name="ex"/>. <paramref name="path"/> is the file or folder the operation worked on; when it is
    /// null the path is taken from the framework message (<c>... path 'X' ...</c>) if there is one.
    /// </summary>
    public static string Describe(Exception ex, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(ex);
        if (ex is AggregateException { InnerExceptions.Count: 1 } agg) return Describe(agg.InnerExceptions[0], path);
        if (ex is RegardValidationException or DemoGuardException or InvalidDataException)
            return ex.Message;

        path ??= PathFrom(ex);
        var where = path == null ? "" : $" ({path})";
        switch (ex)
        {
            case DirectoryNotFoundException:
                return Loc.Format("Err.DirectoryNotFound", where);
            case FileNotFoundException:
                return Loc.Format("Err.FileNotFound", where);
            case PathTooLongException:
                return Loc.Format("Err.PathTooLong", where);
            case UnauthorizedAccessException:
                return Loc.Format("Err.AccessDeniedLong", where);
            case NotSupportedException or ArgumentException when ex is not ArgumentNullException && LooksLikePathError(ex):
                return Loc.Format("Err.PathInvalid", where);
            case OperationCanceledException:
                return Loc.Get("Err.Cancelled");
            case SqliteException sql:
                return sql.SqliteErrorCode switch
                {
                    5 or 6 => Loc.Get("Err.DatabaseLocked"),
                    11 or 26 => Loc.Get("Err.DatabaseCorrupt"),
                    13 => Loc.Get("Err.DiskFullShort"),
                    _ => Loc.Format("Err.DatabaseOther", FirstLine(sql.Message)),
                };
            case IOException io:
                return DescribeIo(io, where);
        }
        return Loc.Format("Err.Unexpected", FirstLine(ex.Message));
    }

    private static string DescribeIo(IOException io, string where)
    {
        switch (io.HResult & 0xFFFF)
        {
            case ErrorDiskFull or ErrorHandleDiskFull:
                return Loc.Format("Err.DiskFull", where);
            case ErrorSharingViolation or ErrorLockViolation:
                return Loc.Format("Err.FileInUseLong", where);
            case ErrorBadNetPath or ErrorNetworkNameDeleted or ErrorBadNetName or ErrorNetworkUnreachable:
                return Loc.Format("Err.NetworkUnreachable", where);
            case ErrorNotReady:
                return Loc.Format("Err.DriveNotReady", where);
            case ErrorWriteProtect:
                return Loc.Format("Err.WriteProtected", where);
            case ErrorFileExists or ErrorAlreadyExists:
                return Loc.Format("Err.NameExists", where);
            case ErrorAccessDenied:
                return Loc.Format("Err.AccessDenied", where);
        }
        if (io.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase) || io.Message.Contains("disk is full", StringComparison.OrdinalIgnoreCase))
            return Loc.Format("Err.DiskFullPlain", where);
        if (io.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase))
            return Loc.Format("Err.FileInUse", where);
        if (io.Message.Contains("directory is not empty", StringComparison.OrdinalIgnoreCase))
            return Loc.Format("Err.DirectoryNotEmpty", where);
        if (io.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            return Loc.Format("Err.NameExists", where);
        // never the English framework text: the Windows error code is what support can look up
        return Loc.Format("Err.IoOther", where, $"0x{(uint)io.HResult:X8}");
    }

    private static bool LooksLikePathError(Exception ex) =>
        ex.Message.Contains("path", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("format", StringComparison.OrdinalIgnoreCase);

    private static string? PathFrom(Exception ex)
    {
        var m = QuotedPath().Match(ex.Message);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\r', '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 200 ? line[..200] + "…" : line;
    }
}
